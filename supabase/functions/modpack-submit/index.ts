import { createClient } from "npm:@supabase/supabase-js@2.121.0";

const corsHeaders = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, apikey, content-type",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};

const DRIVE_FILE_ID = /^[A-Za-z0-9_-]{10,200}$/;
const LOADERS = new Map([
  ["vanilla", "Vanilla"],
  ["forge", "Forge"],
  ["fabric", "Fabric"],
  ["neoforge", "NeoForge"],
  ["quilt", "Quilt"],
  ["other", "Other"],
]);

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { ...corsHeaders, "Content-Type": "application/json" },
  });
}

function cleanText(value: unknown, maxLength: number): string | null {
  if (typeof value !== "string") return null;
  const clean = value.replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]/g, "").trim();
  return clean.length <= maxLength ? clean : null;
}

function normalizeDriveFileUrl(value: unknown): { id: string; url: string } | null {
  if (typeof value !== "string" || value.length > 512) return null;

  let parsed: URL;
  try {
    parsed = new URL(value.trim());
  } catch {
    return null;
  }

  if (
    parsed.protocol !== "https:"
    || parsed.hostname.toLowerCase() !== "drive.google.com"
    || (parsed.port !== "" && parsed.port !== "443")
    || parsed.username !== ""
    || parsed.password !== ""
  ) {
    return null;
  }

  const path = parsed.pathname.replace(/\/$/, "");
  let id: string | null = null;
  const fileMatch = path.match(/^\/file\/d\/([A-Za-z0-9_-]{10,200})\/(?:view|preview)$/i);

  if (fileMatch) {
    id = fileMatch[1];
  } else if (path === "/open" || path === "/uc") {
    const ids = parsed.searchParams.getAll("id");
    if (ids.length === 1) id = ids[0];
  }

  if (!id || !DRIVE_FILE_ID.test(id)) return null;

  const normalized = new URL(`https://drive.google.com/file/d/${id}/view`);
  const resourceKeys = parsed.searchParams.getAll("resourcekey");
  if (resourceKeys.length === 1 && /^[A-Za-z0-9_-]{1,256}$/.test(resourceKeys[0])) {
    normalized.searchParams.set("resourcekey", resourceKeys[0]);
  }
  normalized.searchParams.set("usp", "sharing");

  return { id, url: normalized.toString() };
}

function getClientAddress(request: Request): string {
  const candidates = [
    request.headers.get("cf-connecting-ip"),
    request.headers.get("x-real-ip"),
    request.headers.get("x-forwarded-for")?.split(",")[0]?.trim(),
  ];

  for (const candidate of candidates) {
    if (candidate && candidate.length <= 64 && !/[\r\n]/.test(candidate)) {
      return candidate;
    }
  }

  return "unknown-client-address";
}

async function hashAddress(address: string, secret: string): Promise<string> {
  const encoder = new TextEncoder();
  const key = await crypto.subtle.importKey(
    "raw",
    encoder.encode(secret),
    { name: "HMAC", hash: "SHA-256" },
    false,
    ["sign"],
  );
  const signature = await crypto.subtle.sign("HMAC", key, encoder.encode(address));
  return Array.from(new Uint8Array(signature))
    .map((value) => value.toString(16).padStart(2, "0"))
    .join("");
}

Deno.serve(async (request: Request): Promise<Response> => {
  if (request.method === "OPTIONS") {
    return new Response("ok", { headers: corsHeaders });
  }
  if (request.method !== "POST") {
    return json({ error: "Method not allowed." }, 405);
  }

  const contentLength = Number(request.headers.get("content-length") ?? "0");
  if (Number.isFinite(contentLength) && contentLength > 8192) {
    return json({ error: "The submission is too large." }, 413);
  }

  const projectUrl = Deno.env.get("SUPABASE_URL");
  const secretKey = Deno.env.get("SUPABASE_SECRET_KEY")
    ?? Deno.env.get("SUPABASE_SERVICE_ROLE_KEY");
  if (!projectUrl || !secretKey) {
    return json({ error: "Supabase server environment is incomplete." }, 500);
  }

  let payload: Record<string, unknown>;
  try {
    const raw = await request.text();
    if (raw.length > 8192) return json({ error: "The submission is too large." }, 413);
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
      return json({ error: "Invalid JSON body." }, 400);
    }
    payload = parsed as Record<string, unknown>;
  } catch {
    return json({ error: "Invalid JSON body." }, 400);
  }

  const name = cleanText(payload.name, 64);
  const creatorNickname = cleanText(payload.creator_nickname, 32);
  const description = cleanText(payload.description ?? "", 1000);
  const minecraftVersion = cleanText(payload.minecraft_version, 32);
  const loaderInput = cleanText(payload.loader, 24);
  const driveFile = normalizeDriveFileUrl(payload.drive_url);

  if (!name || name.length < 3) {
    return json({ error: "Название должно содержать от 3 до 64 символов." }, 400);
  }
  if (!creatorNickname || creatorNickname.length < 2) {
    return json({ error: "Имя автора должно содержать от 2 до 32 символов." }, 400);
  }
  if (description === null) {
    return json({ error: "Описание не должно превышать 1000 символов." }, 400);
  }
  if (!minecraftVersion || minecraftVersion.length < 2) {
    return json({ error: "Укажи версию Minecraft." }, 400);
  }
  if (!loaderInput) {
    return json({ error: "Укажи загрузчик модов." }, 400);
  }
  const loader = LOADERS.get(loaderInput.toLowerCase());
  if (!loader) {
    return json({ error: "Загрузчик должен быть Vanilla, Forge, Fabric, NeoForge, Quilt или Other." }, 400);
  }
  if (!driveFile) {
    return json({
      error: "Разрешены только HTTPS-ссылки на отдельные файлы drive.google.com. Ссылки на папки и другие сайты запрещены.",
    }, 400);
  }

  const admin = createClient(projectUrl, secretKey, {
    auth: { persistSession: false, autoRefreshToken: false },
  });

  try {
    // Store only an HMAC of the client address, never the raw IP.
    const addressHash = await hashAddress(getClientAddress(request), secretKey);
    const { data: allowed, error: rateError } = await admin.rpc(
      "consume_community_submission_quota",
      { p_ip_hash: addressHash },
    );

    if (rateError || typeof allowed !== "boolean") {
      return json({ error: "The submission protection is temporarily unavailable. Try again later." }, 503);
    }
    if (!allowed) {
      return json({ error: "Слишком много публикаций с этого подключения. Попробуй снова через час." }, 429);
    }

    const { data: inserted, error: insertError } = await admin
      .from("community_modpacks")
      .insert({
        name,
        creator_nickname: creatorNickname,
        description,
        minecraft_version: minecraftVersion,
        loader,
        drive_file_id: driveFile.id,
        drive_url: driveFile.url,
        is_public: true,
      })
      .select("id, drive_url, created_at")
      .single();

    if (insertError?.code === "23505") {
      return json({ error: "Этот файл Google Drive уже опубликован в каталоге." }, 409);
    }
    if (insertError || !inserted) {
      return json({ error: "Не удалось добавить сборку в каталог." }, 500);
    }

    return json({
      id: inserted.id,
      drive_url: inserted.drive_url,
      created_at: inserted.created_at,
      link_validation: "google_drive_file_url_only",
    }, 201);
  } catch {
    return json({ error: "The submission failed unexpectedly." }, 500);
  }
});

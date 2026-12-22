import { createClient } from "npm:@supabase/supabase-js@2.121.0";

const corsHeaders = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, apikey, content-type",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};
const DRIVE_FILE_ID = /^[A-Za-z0-9_-]{10,200}$/;
const OWNER_TOKEN = /^[A-Za-z0-9_-]{43,64}$/;
const LOADERS = new Map([
  ["vanilla", "Vanilla"], ["forge", "Forge"], ["fabric", "Fabric"],
  ["neoforge", "NeoForge"], ["quilt", "Quilt"], ["other", "Other"],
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
  try { parsed = new URL(value.trim()); } catch { return null; }
  if (parsed.protocol !== "https:" || parsed.hostname.toLowerCase() !== "drive.google.com"
    || (parsed.port !== "" && parsed.port !== "443") || parsed.username !== "" || parsed.password !== "") return null;
  const path = parsed.pathname.replace(/\/$/, "");
  let id: string | null = null;
  const fileMatch = path.match(/^\/file\/d\/([A-Za-z0-9_-]{10,200})\/(?:view|preview)$/i);
  if (fileMatch) id = fileMatch[1];
  else if (path === "/open" || path === "/uc") {
    const ids = parsed.searchParams.getAll("id");
    if (ids.length === 1) id = ids[0];
  }
  if (!id || !DRIVE_FILE_ID.test(id)) return null;
  const normalized = new URL(`https://drive.google.com/file/d/${id}/view`);
  const keys = parsed.searchParams.getAll("resourcekey");
  if (keys.length === 1 && /^[A-Za-z0-9_-]{1,256}$/.test(keys[0])) normalized.searchParams.set("resourcekey", keys[0]);
  normalized.searchParams.set("usp", "sharing");
  return { id, url: normalized.toString() };
}
function getClientAddress(request: Request): string {
  const values = [request.headers.get("cf-connecting-ip"), request.headers.get("x-real-ip"),
    request.headers.get("x-forwarded-for")?.split(",")[0]?.trim()];
  return values.find(value => !!value && value.length <= 64 && !/[\r\n]/.test(value!)) ?? "unknown-client-address";
}
async function hashWithSecret(value: string, secret: string): Promise<string> {
  const encoder = new TextEncoder();
  const key = await crypto.subtle.importKey("raw", encoder.encode(secret),
    { name: "HMAC", hash: "SHA-256" }, false, ["sign"]);
  const signature = await crypto.subtle.sign("HMAC", key, encoder.encode(value));
  return Array.from(new Uint8Array(signature)).map(v => v.toString(16).padStart(2, "0")).join("");
}
async function takeQuota(admin: ReturnType<typeof createClient>, request: Request, secret: string): Promise<boolean> {
  const addressHash = await hashWithSecret(getClientAddress(request), secret);
  const { data, error } = await admin.rpc("consume_community_submission_quota", { p_ip_hash: addressHash });
  return !error && typeof data === "boolean" && data;
}
function validatePayload(payload: Record<string, unknown>) {
  const name = cleanText(payload.name, 64);
  const creatorNickname = cleanText(payload.creator_nickname, 25);
  const description = cleanText(payload.description ?? "", 1000);
  const minecraftVersion = cleanText(payload.minecraft_version, 32);
  const loaderInput = cleanText(payload.loader, 24);
  const modsList = cleanText(payload.mods_list ?? "", 6000);
  const driveFile = normalizeDriveFileUrl(payload.drive_url);
  if (!name || name.length < 3) return { error: "Название должно содержать от 3 до 64 символов." };
  if (!creatorNickname || creatorNickname.length < 3) return { error: "Ник автора должен содержать от 3 до 25 символов." };
  if (description === null) return { error: "Описание не должно превышать 1000 символов." };
  if (!minecraftVersion || minecraftVersion.length < 2) return { error: "Укажи версию Minecraft." };
  if (!loaderInput) return { error: "Укажи загрузчик модов." };
  const loader = LOADERS.get(loaderInput.toLowerCase());
  if (!loader) return { error: "Загрузчик должен быть Vanilla, Forge, Fabric, NeoForge, Quilt или Other." };
  if (modsList === null) return { error: "Список модов слишком длинный." };
  if (!driveFile) return { error: "Разрешены только HTTPS-ссылки на отдельные файлы drive.google.com." };
  return { value: { name, creatorNickname, description, minecraftVersion, loader, modsList, driveFile } };
}

Deno.serve(async (request: Request): Promise<Response> => {
  if (request.method === "OPTIONS") return new Response("ok", { headers: corsHeaders });
  if (request.method !== "POST") return json({ error: "Method not allowed." }, 405);
  const contentLength = Number(request.headers.get("content-length") ?? "0");
  if (Number.isFinite(contentLength) && contentLength > 8192) return json({ error: "The submission is too large." }, 413);

  const projectUrl = Deno.env.get("SUPABASE_URL");
  const secretKey = Deno.env.get("SUPABASE_SECRET_KEY") ?? Deno.env.get("SUPABASE_SERVICE_ROLE_KEY");
  if (!projectUrl || !secretKey) return json({ error: "Supabase server environment is incomplete." }, 500);

  let payload: Record<string, unknown>;
  try {
    const raw = await request.text();
    if (raw.length > 8192) return json({ error: "The submission is too large." }, 413);
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) return json({ error: "Invalid JSON body." }, 400);
    payload = parsed as Record<string, unknown>;
  } catch { return json({ error: "Invalid JSON body." }, 400); }

  const ownerToken = payload.owner_token;
  if (typeof ownerToken !== "string" || !OWNER_TOKEN.test(ownerToken))
    return json({ error: "Не удалось создать ключ владельца публикации. Перезапусти отправку." }, 400);

  const validated = validatePayload(payload);
  if ("error" in validated) return json({ error: validated.error }, 400);

  const admin = createClient(projectUrl, secretKey, { auth: { persistSession: false, autoRefreshToken: false } });
  try {
    if (!await takeQuota(admin, request, secretKey))
      return json({ error: "Лимит публикаций достигнут: не более трёх действий в час с одного подключения." }, 429);

    const ownerTokenHash = await hashWithSecret(ownerToken, secretKey);
    const { data, error } = await admin.from("community_modpacks").insert({
      name: validated.value.name,
      creator_nickname: validated.value.creatorNickname,
      description: validated.value.description,
      minecraft_version: validated.value.minecraftVersion,
      loader: validated.value.loader,
      drive_file_id: validated.value.driveFile.id,
      drive_url: validated.value.driveFile.url,
      mods_list: validated.value.modsList,
      owner_token_hash: ownerTokenHash,
      is_public: true,
    }).select("id, created_at").single();

    if (error?.code === "23505") return json({ error: "Этот файл или ключ публикации уже используется." }, 409);
    if (error || !data) return json({ error: "Не удалось добавить сборку в каталог." }, 500);
    return json({ id: data.id, created_at: data.created_at }, 201);
  } catch { return json({ error: "The submission failed unexpectedly." }, 500); }
});

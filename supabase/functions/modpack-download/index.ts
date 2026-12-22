import { createClient } from "npm:@supabase/supabase-js@2.102.0";

const corsHeaders = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, apikey, content-type",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { ...corsHeaders, "Content-Type": "application/json" },
  });
}

Deno.serve(async (request: Request): Promise<Response> => {
  if (request.method === "OPTIONS") {
    return new Response("ok", { headers: corsHeaders });
  }
  if (request.method !== "POST") {
    return json({ error: "Method not allowed." }, 405);
  }

  const projectUrl = Deno.env.get("SUPABASE_URL");
  const secretKey = Deno.env.get("SUPABASE_SECRET_KEY")
    ?? Deno.env.get("SUPABASE_SERVICE_ROLE_KEY");

  if (!projectUrl || !secretKey) {
    return json({ error: "Supabase server environment is incomplete." }, 500);
  }

  let payload: { modpack_id?: string };
  try {
    payload = await request.json();
  } catch {
    return json({ error: "Invalid JSON body." }, 400);
  }

  const modpackId = payload.modpack_id;
  if (!modpackId || !/^[0-9a-f-]{36}$/i.test(modpackId)) {
    return json({ error: "A valid modpack_id is required." }, 400);
  }

  const admin = createClient(projectUrl, secretKey, {
    auth: { persistSession: false, autoRefreshToken: false },
  });

  try {
    const { data: pack, error: packError } = await admin
      .from("modpacks")
      .select("id, archive_path, is_public")
      .eq("id", modpackId)
      .eq("is_public", true)
      .not("published_at", "is", null)
      .maybeSingle();

    if (packError || !pack || typeof pack.archive_path !== "string") {
      return json({ error: "Published modpack not found." }, 404);
    }

    // The bucket remains private; only a five-minute URL for a published row is returned.
    const { data: signed, error: signedError } = await admin.storage
      .from("modpacks")
      .createSignedUrl(pack.archive_path, 300);

    if (signedError || !signed?.signedUrl) {
      return json({ error: "Could not create a temporary download URL." }, 500);
    }

    return json({
      signed_url: signed.signedUrl,
      expires_in: 300,
    });
  } catch {
    return json({ error: "The download request failed unexpectedly." }, 500);
  }
});

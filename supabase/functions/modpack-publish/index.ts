import { createClient } from "npm:@supabase/supabase-js@2.121.0";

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

  const authorization = request.headers.get("Authorization");
  const bearer = authorization?.replace(/^Bearer\s+/i, "");
  if (!bearer || bearer === authorization) {
    return json({ error: "Sign in with Vector ID before publishing." }, 401);
  }

  const projectUrl = Deno.env.get("SUPABASE_URL");
  const publicKey = Deno.env.get("SUPABASE_ANON_KEY")
    ?? Deno.env.get("SUPABASE_PUBLISHABLE_KEY");
  const secretKey = Deno.env.get("SUPABASE_SECRET_KEY")
    ?? Deno.env.get("SUPABASE_SERVICE_ROLE_KEY");

  if (!projectUrl || !publicKey || !secretKey) {
    return json({ error: "Supabase server environment is incomplete." }, 500);
  }

  const userClient = createClient(projectUrl, publicKey, {
    auth: { persistSession: false, autoRefreshToken: false },
    global: { headers: { Authorization: "Bearer " + bearer } },
  });
  const admin = createClient(projectUrl, secretKey, {
    auth: { persistSession: false, autoRefreshToken: false },
  });

  try {
    const { data: userData, error: userError } = await userClient.auth.getUser();
    const user = userData.user;
    if (userError || !user) {
      return json({ error: "The Vector ID session is invalid or expired." }, 401);
    }
    if (!user.email_confirmed_at) {
      return json({ error: "Confirm your email before publishing a modpack." }, 403);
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

    const { data: profile, error: profileError } = await admin
      .from("vector_profiles")
      .select("nickname")
      .eq("id", user.id)
      .maybeSingle();

    if (profileError || !profile?.nickname) {
      return json({ error: "Create your Vector ID nickname before publishing." }, 409);
    }

    const { data: pack, error: packError } = await admin
      .from("modpacks")
      .select("id, owner_id, archive_path, is_public")
      .eq("id", modpackId)
      .eq("owner_id", user.id)
      .maybeSingle();

    if (packError || !pack) {
      return json({ error: "The modpack was not found for this Vector ID." }, 404);
    }
    if (pack.is_public) {
      return json({ error: "This modpack is already published." }, 409);
    }

    const expectedPrefix = user.id + "/";
    if (
      typeof pack.archive_path !== "string"
      || !pack.archive_path.startsWith(expectedPrefix)
      || pack.archive_path.includes("..")
    ) {
      return json({ error: "The archive path is not owned by this account." }, 400);
    }

    const { data: signedCheck, error: fileError } = await admin.storage
      .from("modpacks")
      .createSignedUrl(pack.archive_path, 60);

    if (fileError || !signedCheck?.signedUrl) {
      return json({ error: "Upload the ZIP archive before publishing." }, 409);
    }

    const publishedAt = new Date().toISOString();
    const { data: updated, error: updateError } = await admin
      .from("modpacks")
      .update({
        is_public: true,
        published_by_nickname_snapshot: profile.nickname,
        published_at: publishedAt,
      })
      .eq("id", modpackId)
      .eq("owner_id", user.id)
      .eq("is_public", false)
      .select("id, published_at, published_by_nickname_snapshot")
      .maybeSingle();

    if (updateError || !updated) {
      return json({ error: "The modpack could not be published." }, 500);
    }

    return json({
      id: updated.id,
      published_at: updated.published_at,
      published_by_nickname_snapshot: updated.published_by_nickname_snapshot,
    });
  } catch {
    return json({ error: "The publication request failed unexpectedly." }, 500);
  }
});

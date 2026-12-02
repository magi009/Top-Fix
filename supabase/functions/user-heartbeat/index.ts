import { createClient } from "https://esm.sh/@supabase/supabase-js@2";

const cors = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, apikey, content-type",
  "Access-Control-Allow-Methods": "POST, OPTIONS",
};

const serviceUrl = Deno.env.get("SUPABASE_URL")!;
const serviceKey = Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!;
const sourceAuthUrl = (Deno.env.get("SOURCE_AUTH_URL") || "").replace(/\/$/, "");
const sourceAuthKey = Deno.env.get("SOURCE_AUTH_ANON_KEY") || "";
const db = createClient(serviceUrl, serviceKey, { auth: { persistSession: false } });

const defaultServices = {
  onlineServices: true,
  accountAndLogin: true,
  manifestDownloads: true,
  pluginUpdates: true,
  appUpdates: true,
};

function reply(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { ...cors, "Content-Type": "application/json" },
  });
}

Deno.serve(async (request: Request) => {
  if (request.method === "OPTIONS") return new Response("ok", { headers: cors });
  if (request.method !== "POST") return reply({ error: "method_not_allowed" }, 405);
  if (!sourceAuthUrl || !sourceAuthKey) return reply({ error: "auth_source_not_configured" }, 503);

  const authorization = request.headers.get("Authorization") || "";
  const match = authorization.match(/^Bearer\s+(.+)$/i);
  if (!match) return reply({ error: "sign_in_required" }, 401);

  // Verify the Discord-backed Supabase session against the existing auth service.
  // Never trust the email or Discord identity supplied by the desktop client.
  let user: Record<string, unknown>;
  try {
    const response = await fetch(`${sourceAuthUrl}/auth/v1/user`, {
      headers: { apikey: sourceAuthKey, Authorization: `Bearer ${match[1]}` },
    });
    if (!response.ok) return reply({ error: "invalid_session" }, 401);
    user = await response.json();
  } catch {
    return reply({ error: "auth_service_unavailable" }, 503);
  }

  const userId = typeof user.id === "string" ? user.id : "";
  const email = typeof user.email === "string" ? user.email : "";
  if (!userId || !/^[0-9a-f-]{36}$/i.test(userId)) return reply({ error: "invalid_identity" }, 401);

  const metadata = (user.user_metadata && typeof user.user_metadata === "object")
    ? user.user_metadata as Record<string, unknown> : {};
  const identities = Array.isArray(user.identities) ? user.identities as Array<Record<string, unknown>> : [];
  const discord = identities.find((identity) => String(identity.provider || "").toLowerCase() === "discord");
  const discordData = (discord?.identity_data && typeof discord.identity_data === "object")
    ? discord.identity_data as Record<string, unknown> : {};

  const discordId = String(
    discordData.provider_id || discordData.sub || discord?.user_id || discord?.id || "",
  );
  const discordUsername = String(
    discordData.username || metadata.username || discordData.global_name ||
    metadata.global_name || metadata.full_name || metadata.name || email || "Discord",
  );
  const displayName = String(
    discordData.global_name || metadata.global_name || metadata.full_name || metadata.name || discordUsername,
  );
  const avatarUrl = String(discordData.avatar_url || metadata.avatar_url || "");

  const { data, error } = await db
    .from("topfix_managed_users")
    .upsert({
      user_id: userId,
      email,
      display_name: displayName.slice(0, 120),
      discord_user_id: discordId.slice(0, 80),
      discord_username: discordUsername.slice(0, 120),
      discord_avatar_url: avatarUrl.slice(0, 500) || null,
      last_seen_at: new Date().toISOString(),
      updated_at: new Date().toISOString(),
    }, { onConflict: "user_id" })
    .select("enabled, notice, services")
    .single();

  if (error || !data) return reply({ error: "presence_write_failed" }, 503);

  const services = { ...defaultServices, ...(data.services || {}) };
  return reply({
    enabled: data.enabled,
    notice: data.notice || "",
    services,
    identity: {
      displayName,
      email,
      discordUsername,
      discordUserId: discordId,
      discordAvatarUrl: avatarUrl,
    },
    serverTime: new Date().toISOString(),
  });
});

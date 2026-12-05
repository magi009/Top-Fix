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
const avatarIds = new Set(["fox", "cat", "panda", "frog", "penguin", "owl", "robot", "star"]);
const usernamePattern = /^[a-zA-Z0-9_]{3,24}$/;

function reply(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { ...cors, "Content-Type": "application/json" },
  });
}

function isIpAddress(value: string): boolean {
  if (/^\d{1,3}(\.\d{1,3}){3}$/.test(value))
    return value.split(".").every((part) => Number(part) >= 0 && Number(part) <= 255);
  return value.includes(":") && /^[0-9a-f:]+$/i.test(value) && value.length <= 45;
}

function clientIp(request: Request): string {
  const forwarded = request.headers.get("x-forwarded-for")?.split(",")[0]?.trim() || "";
  const candidate = request.headers.get("cf-connecting-ip")?.trim() || forwarded;
  return isIpAddress(candidate) ? candidate : "";
}

Deno.serve(async (request: Request) => {
  if (request.method === "OPTIONS") return new Response("ok", { headers: cors });
  if (request.method !== "POST") return reply({ error: "method_not_allowed" }, 405);
  if (!sourceAuthUrl || !sourceAuthKey) return reply({ error: "auth_source_not_configured" }, 503);

  const authorization = request.headers.get("Authorization") || "";
  const match = authorization.match(/^Bearer\s+(.+)$/i);
  if (!match) return reply({ error: "sign_in_required" }, 401);

  let body: Record<string, unknown>;
  try {
    const parsed = await request.json();
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed))
      return reply({ error: "invalid_json" }, 400);
    body = parsed as Record<string, unknown>;
  } catch {
    return reply({ error: "invalid_json" }, 400);
  }

  // Verify the Discord-backed Supabase session against the existing auth service.
  // Never trust the email or provider identity supplied by the desktop client.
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

  const sessionId = typeof body.sessionId === "string" && /^[0-9a-f-]{36}$/i.test(body.sessionId)
    ? body.sessionId
    : "";
  if (!sessionId) return reply({ error: "invalid_session_id" }, 400);

  const requestedUsername = typeof body.profileUsername === "string"
    ? body.profileUsername.trim()
    : "";
  const requestedAvatar = typeof body.avatarId === "string" ? body.avatarId : "";
  if (requestedUsername && !usernamePattern.test(requestedUsername))
    return reply({ error: "invalid_username", profileRequired: true }, 400);
  if (requestedAvatar && !avatarIds.has(requestedAvatar))
    return reply({ error: "invalid_avatar", profileRequired: true }, 400);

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

  const { data: existing, error: existingError } = await db
    .from("topfix_managed_users")
    .select("profile_username,avatar_id,ip_logging_consent_at,admin_approved,enabled,notice")
    .eq("user_id", userId)
    .maybeSingle();
  if (existingError) return reply({ error: "presence_read_failed" }, 503);

  // Profile is selected once. Subsequent heartbeats use the server's saved identity so a modified
  // client cannot silently rename another account or evade an account-level block by changing aliases.
  const profileUsername = existing?.profile_username || requestedUsername || null;
  const avatarId = existing?.avatar_id || requestedAvatar || null;
  const consentAt = existing?.ip_logging_consent_at ||
    (body.ipLoggingAccepted === true ? new Date().toISOString() : null);

  const userRecord: Record<string, unknown> = {
    user_id: userId,
    email,
    display_name: displayName.slice(0, 120),
    discord_user_id: discordId.slice(0, 80),
    discord_username: discordUsername.slice(0, 120),
    discord_avatar_url: avatarUrl.slice(0, 500) || null,
    last_seen_at: new Date().toISOString(),
    updated_at: new Date().toISOString(),
  };
  if (!existing || existing.admin_approved !== true) {
    userRecord.enabled = false;
    userRecord.notice = "Tu cuenta está pendiente de aprobación por el administrador.";
  }
  if (!existing?.profile_username && requestedUsername) userRecord.profile_username = requestedUsername;
  if (!existing?.avatar_id && requestedAvatar) userRecord.avatar_id = requestedAvatar;
  if (!existing?.ip_logging_consent_at && body.ipLoggingAccepted === true)
    userRecord.ip_logging_consent_at = consentAt;

  const { data, error } = await db
    .from("topfix_managed_users")
    .upsert(userRecord, { onConflict: "user_id" })
    .select("enabled,admin_approved,notice,services,profile_username,avatar_id,ip_logging_consent_at")
    .single();

  if (error?.code === "23505") return reply({ error: "username_taken", profileRequired: true }, 409);
  if (error || !data) return reply({ error: "presence_write_failed" }, 503);

  const profileRequired = !data.profile_username || !data.avatar_id || !data.ip_logging_consent_at;
  if (!profileRequired) {
    const { error: sessionError } = await db.from("topfix_managed_sessions").upsert({
      session_id: sessionId,
      user_id: userId,
      ip_address: clientIp(request),
      last_seen_at: new Date().toISOString(),
      client_version: typeof body.clientVersion === "string" ? body.clientVersion.slice(0, 40) : "",
    }, { onConflict: "session_id" });
    if (sessionError) return reply({ error: "session_write_failed" }, 503);
  }

  // Keep only near-live presence records. IPs from disconnected sessions age out within 45 seconds.
  await db.from("topfix_managed_sessions")
    .delete()
    .lt("last_seen_at", new Date(Date.now() - 45 * 1000).toISOString());

  const services = { ...defaultServices, ...(data.services || {}) };
  return reply({
    enabled: data.enabled,
    notice: data.notice || "",
    services,
    profileRequired,
    profile: {
      username: data.profile_username || "",
      avatarId: data.avatar_id || "",
      ipLoggingAccepted: Boolean(data.ip_logging_consent_at),
    },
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

import { createClient } from "https://esm.sh/@supabase/supabase-js@2";

const cors = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Headers": "authorization, apikey, content-type, x-topfix-admin-key",
  "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
};

const db = createClient(
  Deno.env.get("SUPABASE_URL")!,
  Deno.env.get("SUPABASE_SERVICE_ROLE_KEY")!,
  { auth: { persistSession: false } },
);
const adminKey = Deno.env.get("TOPFIX_ADMIN_KEY") || "";
const serviceNames = [
  "onlineServices",
  "accountAndLogin",
  "manifestDownloads",
  "pluginUpdates",
  "appUpdates",
] as const;

function reply(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { ...cors, "Content-Type": "application/json" },
  });
}

function constantTimeEqual(left: string, right: string) {
  if (!left || !right || left.length !== right.length) return false;
  let difference = 0;
  for (let i = 0; i < left.length; i++) difference |= left.charCodeAt(i) ^ right.charCodeAt(i);
  return difference === 0;
}

function isServiceOverrides(value: unknown): value is Record<string, boolean> {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  return Object.entries(value).every(([key, enabled]) =>
    serviceNames.includes(key as typeof serviceNames[number]) && typeof enabled === "boolean");
}

Deno.serve(async (request: Request) => {
  if (request.method === "OPTIONS") return new Response("ok", { headers: cors });
  if (!adminKey || !constantTimeEqual(request.headers.get("x-topfix-admin-key") || "", adminKey))
    return reply({ error: "admin_unauthorized" }, 401);

  if (request.method === "GET") {
    const { data, error } = await db
      .from("topfix_managed_users")
      .select("user_id,email,display_name,discord_user_id,discord_username,discord_avatar_url,profile_username,avatar_id,admin_approved,first_seen_at,last_seen_at,enabled,notice,services,updated_at")
      .order("last_seen_at", { ascending: false })
      .limit(2000);

    if (error) return reply({ error: "user_list_unavailable" }, 503);
    const onlineCutoffIso = new Date(Date.now() - 45 * 1000).toISOString();
    await db.from("topfix_managed_sessions").delete().lt("last_seen_at", onlineCutoffIso);
    const userIds = (data || []).map((user) => user.user_id);
    const { data: sessions, error: sessionsError } = userIds.length
      ? await db.from("topfix_managed_sessions")
        .select("session_id,user_id,ip_address,last_seen_at,client_version")
        .in("user_id", userIds)
        .gte("last_seen_at", onlineCutoffIso)
        .order("last_seen_at", { ascending: false })
      : { data: [], error: null };
    if (sessionsError) return reply({ error: "session_list_unavailable" }, 503);

    type ActiveSession = {
      session_id: string;
      user_id: string;
      ip_address: string;
      last_seen_at: string;
      client_version: string;
    };
    const sessionsByUser = new Map<string, ActiveSession[]>();
    for (const session of sessions || []) {
      const userSessions = sessionsByUser.get(session.user_id) || [];
      userSessions.push(session);
      sessionsByUser.set(session.user_id, userSessions);
    }
    return reply({
      users: (data || []).map((user) => ({
        ...user,
        sessions: sessionsByUser.get(user.user_id) || [],
        online: (sessionsByUser.get(user.user_id) || []).length > 0,
      })),
      serverTime: new Date().toISOString(),
    });
  }

  if (request.method !== "POST") return reply({ error: "method_not_allowed" }, 405);

  let body: Record<string, unknown>;
  try {
    body = await request.json();
  } catch {
    return reply({ error: "invalid_json" }, 400);
  }

  const userId = typeof body.userId === "string" ? body.userId : "";
  if (!/^[0-9a-f-]{36}$/i.test(userId)) return reply({ error: "invalid_user_id" }, 400);

  const updates: Record<string, unknown> = { updated_at: new Date().toISOString() };
  if (typeof body.enabled === "boolean") {
    updates.enabled = body.enabled;
    updates.admin_approved = true;
  }
  if (typeof body.notice === "string") updates.notice = body.notice.slice(0, 500);
  if (body.services !== undefined) {
    if (!isServiceOverrides(body.services)) return reply({ error: "invalid_services" }, 400);
    updates.services = body.services;
  }

  if (Object.keys(updates).length === 1) return reply({ error: "empty_update" }, 400);

  const { data, error } = await db
    .from("topfix_managed_users")
    .update(updates)
    .eq("user_id", userId)
    .select("user_id,enabled,admin_approved,notice,services")
    .single();

  if (error || !data) return reply({ error: "user_update_failed" }, 404);
  return reply({ user: data, updatedAt: new Date().toISOString() });
});

# Top-Fix remote user control backend

This Supabase project is separate from `db.lua.tools`. It does not replace Discord sign-in.
The user app verifies its existing Discord-backed Supabase access token against `SOURCE_AUTH_URL`
before recording presence or returning the user's service policy.

## Deploy

1. Create a Supabase project owned by the Top-Fix maintainer.
2. Apply `migrations/20261202000000_topfix_user_management.sql` in the SQL editor or with the Supabase CLI.
3. Set Edge Function secrets in the Supabase dashboard (Project Settings → Edge Functions → Secrets):

   - `SOURCE_AUTH_URL`: `https://db.lua.tools`
   - `SOURCE_AUTH_ANON_KEY`: the public anon key already used by Top-Fix
   - `TOPFIX_ADMIN_KEY`: a newly generated, high-entropy secret used only by the admin app

   Supabase provides `SUPABASE_URL` and `SUPABASE_SERVICE_ROLE_KEY` to Edge Functions automatically.
   Never put the service-role key in either desktop app or commit it to GitHub.

4. Deploy `user-heartbeat` and `admin-users` with JWT verification disabled as configured in
   `config.toml`. Each function performs its own authentication:
   - `user-heartbeat` validates the user's bearer token against the existing Discord auth service.
   - `admin-users` checks the separate admin key.
5. Configure the public project URL and anon key in the client/admin apps. The anon key is public;
   the admin key is not. The admin app must ask for the admin key and store it using Windows DPAPI.
6. Configure the user app to poll `user-heartbeat` while signed in, display the returned notice,
   and locally sign out when its account is disabled. The admin list should display the linked Discord
   username and ID returned from the verified auth service.

## Limits and privacy

- The Discord identity fields are read from the verified auth response, never accepted from the client.
- The backend cannot remove a Discord identity from the third-party `db.lua.tools` auth project.
  A disable action can clear the local Top-Fix session and stop controlled Top-Fix requests.
- “Online” is an approximate presence signal based on a recent heartbeat, not a live socket.

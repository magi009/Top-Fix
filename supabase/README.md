# Top-Fix remote user control backend

This Supabase project is separate from `db.lua.tools` and from both Windows executables. The Admin app
is an independent program; the user app keeps Discord OAuth and sends its verified session heartbeat
to this backend. No separate Top-Fix password is introduced.

## Deploy

1. Create a Supabase project owned by the Top-Fix maintainer.
2. Apply `migrations/20261202000000_topfix_user_management.sql` in the SQL editor or with the Supabase CLI.
   It creates the managed user and near-live session tables. New and pre-existing accounts remain
   unapproved until an Admin operator explicitly activates them. The username is unique case-insensitively.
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
6. The user app requires Discord sign-in, a unique display name, an avatar, and acknowledgement that
   the current IP is visible to the administrator. It sends a heartbeat every 10 seconds while running,
   but remains blocked until the Admin executable approves the account. Admin is configured separately
   and lists the Discord identity, selected alias, and active IP/session count. Approval and revocation
   are account-scoped by the verified Discord-backed user ID.

## Limits and privacy

- The Discord identity fields are read from the verified auth response, never accepted from the client.
- The backend cannot remove a Discord identity from the third-party `db.lua.tools` auth project.
  A disable action can clear the local Top-Fix session and stop controlled Top-Fix requests.
- “Online” is approximate presence based on a recent heartbeat, not a live socket. The Admin list
  refreshes every 10 seconds; a blocked client observes the change on its next heartbeat, generally
  within about 10 seconds while connected. Requests already in progress may finish.
- Session IPs are shown only to the Admin app and expire from active presence after 45 seconds without
  a heartbeat (the 10-second admin refresh may keep the previous display briefly). The user must
  acknowledge this disclosure in the client before presence is recorded.

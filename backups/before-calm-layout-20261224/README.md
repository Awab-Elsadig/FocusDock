# Focus Dock
A compact always-on-top Windows checklist for keeping the current work in view.

- The checklist starts open, with Current Focus first in Active and waiting items below. Drag the header to the top, left, or right edge; position and the open/collapsed state are remembered. Click the header or press Esc to collapse manually. Switching apps no longer collapses it. True fullscreen apps temporarily hide it.
- Press Enter to add multiple numbered, color-tinted tasks without leaving the input. Use Wait for something like a video render, and use Done to finish it independently.
- Undo the last completion or deletion, or restore any of the last 20 items from Done.
- Right-click the notch to toggle startup or quit. Tasks stay on this PC and survive restarts.

Build with the .NET 11 Windows Desktop SDK: `dotnet publish -c Release -o publish`.

## Updating as work happens

Use the local assistant update inbox instead of editing live task files. Save a UTF-8 JSON file atomically to %LOCALAPPDATA%\FocusDock\updates\<unique-id>.json. Each request has an exact task title (upserts without repeating an existing task), optional waiting status, and optional step statuses. The app processes these within a second and syncs task changes to Awabio. Steps are device-local. An existing finished task is not reopened by an update. Only the user checks off an entire task; the assistants update verified steps and waiting status.

Example:
    {"title":"Optimization Team 2: presentation","waiting":false,"steps":[{"title":"Paper approved","done":true},{"title":"MATLAB example","done":false}]}

Write updates at meaningful changes (completed steps, new blocking dependency, new next action) rather than collecting them for a daily batch. The .applied suffix confirms the app processed the request; .invalid means the request needs correction. Keep task titles stable and do not reset a user-completed step merely because its state is unknown.

## Optional Awabio Current Focus

Set the Windows user environment variables FOCUSDOCK_FOCUS_URL (the trusted HTTPS URL ending in /api/focus-dock) and FOCUSDOCK_FOCUS_TOKEN (its dedicated read token). Restart Focus Dock to activate the connection. The app sends a Bearer-authenticated GET and expects JSON containing one title (up to 120 characters) or null. This view updates at startup and when the dock is opened or clicked, and never writes to Awabio. Active and Done remain local and unchanged. Leave the variables unset to use the original local-only dock.

## Optional Awabio Tasks sync

Set FOCUSDOCK_TASKS_TOKEN to a separate Tasks sync token. The dock reuses the trusted origin from FOCUSDOCK_FOCUS_URL. Without a Tasks token the local-only Active/Done behavior stays available. With it, the dock sends its own changes right away and reads Awabio at startup and when it is opened or clicked. It does not poll; only a failed sync is retried, once a minute until it succeeds. It keeps local changes during outages, uses stable IDs to avoid duplicate imports, and waits for the Undo grace period before syncing a deletion. The Done view still shows the most recent 20; older synced history is retained rather than deleted online.

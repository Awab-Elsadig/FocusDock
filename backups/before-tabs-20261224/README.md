# Focus Dock
A compact always-on-top Windows checklist for keeping the current work in view.

- Closed, the dock shows the number of active tasks and a + button. Click + to type a task and press Enter. Click the number to open the list, and Esc or the header to close it. Drag it to the top, left or right edge. Its position and open or closed state are remembered. Fullscreen apps hide it temporarily.
- Subtasks are hidden behind a count such as 2/5. Hover over a task for its tools: make it the focus, add a subtask, move it to Waiting, or delete it.
- The focus is chosen in the dock, saved on this PC, and shown first.
- Waiting and Done are folded at the bottom. Undo the last completion or deletion within 5 seconds, or restore any of the last 20 items from Done.
- Right-click the header to toggle startup, snap to an edge or quit. Tasks stay on this PC and survive restarts.
- Animations follow the Windows "Animation effects" setting.

Build with the .NET 11 Windows Desktop SDK: `dotnet publish -c Release -o publish`.

## Updating as work happens

Use the local assistant update inbox instead of editing live task files. Save a UTF-8 JSON file atomically to %LOCALAPPDATA%\FocusDock\updates\<unique-id>.json. Each request has an exact task title (upserts without repeating an existing task), optional waiting status, and optional step statuses. The app processes these within a second and syncs task changes to Awabio. Steps are device-local. An existing finished task is not reopened by an update. Only the user checks off an entire task; the assistants update verified steps and waiting status.

Example:
    {"title":"Optimization Team 2: presentation","waiting":false,"steps":[{"title":"Paper approved","done":true},{"title":"MATLAB example","done":false}]}

Write updates at meaningful changes (completed steps, new blocking dependency, new next action) rather than collecting them for a daily batch. The .applied suffix confirms the app processed the request; .invalid means the request needs correction. Keep task titles stable and do not reset a user-completed step merely because its state is unknown.

## Optional Awabio Tasks sync

Set the Windows user environment variables FOCUSDOCK_FOCUS_URL (the trusted HTTPS URL ending in /api/focus-dock; only its origin is used) and FOCUSDOCK_TASKS_TOKEN (the Tasks sync token), then restart the dock. The Current Focus title is no longer read from Awabio. Without a Tasks token the local-only Active/Done behavior stays available. With it, the dock sends its own changes right away and reads Awabio at startup and when it is opened or clicked. It does not poll. A failed sync is retried once a minute, five times at most; the next change or opening tries again. It keeps local changes during outages, uses stable IDs to avoid duplicate imports, and waits for the Undo grace period before syncing a deletion. The Done view still shows the most recent 20; older synced history is retained rather than deleted online.

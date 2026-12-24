# Focus Dock
A compact always-on-top Windows checklist for keeping the current work in view.

- Closed, the dock shows the number of active tasks and a + button. Click + to type a task and press Enter. Click the number to open the list, and click outside, press Esc or click the header to close it. Drag it to the top, left or right edge. Its position is remembered and it starts closed. Fullscreen apps hide it temporarily.
- Subtasks are saved with their task and hidden behind a count such as 2/5. Each task has icons to add a subtask, move it to Waiting, or delete it. Only the checkbox completes a task. Drag a task or subtask to reorder it, and click its title to edit it. Everything that works with the keyboard also has a button.
- Active, Waiting and Done are tabs at the top. Quick add has a button that closes when empty and adds when typed. Undo the last completion or deletion within 5 seconds, or restore any of the last 20 items from Done.
- Right-click the header to toggle startup, snap to an edge or quit. Tasks stay on this PC and survive restarts.
- Animations follow the Windows "Animation effects" setting.

## Build and run

You need Windows and the [.NET 11 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet publish -c Release -o publish
.\publish\FocusDock.exe
```

## Optional Awabio Tasks sync

[Awabio](https://awaab.dev) is my personal workspace app. You do not need it to use the dock.

Set the Windows user environment variables FOCUSDOCK_FOCUS_URL (the trusted HTTPS URL ending in /api/focus-dock; only its origin is used) and FOCUSDOCK_TASKS_TOKEN (the Tasks sync token), then restart the dock.  Without a Tasks token the local-only Active/Done behavior stays available. With it, the dock sends its own changes right away and reads Awabio at startup and when it is opened or clicked. It does not poll. A failed sync is retried once a minute, five times at most; the next change or opening tries again. It syncs each task's Active, Waiting or Done status and its subtasks in both directions. When both sides changed, each field and each subtask is merged on its own. The first subtask sync joins both checklists and removes nothing. The order of tasks syncs too. An Awabio without subtask or order sync still works; those then stay on this PC. It keeps local changes during outages, uses stable IDs to avoid duplicate imports, and waits for the Undo grace period before syncing a deletion. The Done view still shows the most recent 20; older synced history is retained rather than deleted online.

## License

MIT. The bundled Plus Jakarta Sans font has its own license in `Assets/OFL-PlusJakartaSans.txt`.

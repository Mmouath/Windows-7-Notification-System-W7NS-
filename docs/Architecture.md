# Architecture

- `src/W7NS.App`: WPF shell, dashboard, navigation and custom notification window.
- `src/W7NS.NotificationListener`: Windows Toast listener adapter and normalized notification model.

The renderer currently lives in the app assembly; extracting a dedicated `W7NS.NotificationRenderer` project remains work. The listener has a normalized `NotificationItem` boundary for future adapters.

The renderer uses a single transparent WPF window with per-pixel alpha compositing and an in-window DropShadowEffect. It creates no separate shadow window, uses no color key, and holds no manually locked bitmap. This prototype does not yet implement native Windows 7 Aero glass or queue management.

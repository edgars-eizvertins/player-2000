# Player 2000

A small desktop player with the feel of the year 2000. It shows your Spotify playlists and plays them
through the official Spotify app on the same computer.

## What you need

- Linux with the .NET 10 SDK (Windows is planned)
- The Spotify desktop app and a Premium account
- `http://127.0.0.1:5543/callback` as a redirect address of the app in the
  [Spotify dashboard](https://developer.spotify.com/dashboard)

## Run

```bash
dotnet run -c Release --project src/Player2000
```

The first start opens the browser for the Spotify login. The login is kept in the system keyring.

Add `-- --demo` to look around with invented music, without Spotify.

## Keys

| Key | Action |
|---|---|
| Space | Play or pause |
| Z, X, C, B | Previous, play, pause, next |
| S, R | Shuffle, repeat |
| Enter | Play the selected track |
| J or Ctrl+F | Search |

In the search box, Enter plays the first track (or opens the first album, artist or playlist), Down
moves into the results and Esc ends the search.

## Test

```bash
dotnet test
```

Tests need neither Spotify nor a screen. They leave pictures of the window in `artifacts/`.

## Next

- Editing playlists
- Smaller memory use (now about 250 MB)
- Media keys, tray icon, compact mode, Windows

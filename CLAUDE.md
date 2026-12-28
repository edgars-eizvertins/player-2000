# Player 2000

Avalonia 12 desktop player on .NET 10. It controls the official Spotify app and never handles audio.
`README.md` covers running and keys.

## Layout (`src/Player2000`)

- `Music/`: models and the three interfaces the window depends on (account, library, player)
- `Spotify/`: login (PKCE, no client secret) and the Web API. `SpotifyJson` does all parsing
- `Playback/`: `MprisClient` controls the Spotify app over D-Bus; `SpotifyAppPlayer` adds the Web API
  call that chooses what to play
- `TrackSource` is anything that holds tracks: a playlist, Liked Songs, an album or a track search
- `Demo/DemoSpotify.cs`: invented music for `--demo` and the tests
- `ViewModels/MainViewModel.cs`: all behaviour. `Views/Skin.axaml`: all colours and control looks

## Rules

- **No Spotify content in this repository or in AI tools** (Spotify Developer Terms, IV.4.a). Use
  `--demo` for screenshots, and invented data in tests. Do not print real track or playlist names.
- Not allowed by Spotify: crossfade, analysing the audio (so no real visualizer), downloads, selling
  the app. The name must not start with "Spot". Track info must link back to Spotify.
- Own artwork only. Do not copy Winamp skins.
- Never start music on another device by guessing: match this computer's name.
- Everyday controls go over D-Bus, not the Web API, to stay fast and clear of rate limits.
- Problems appear on the display line, not in pop-ups.

## Traps

- Spotify renamed `tracks` to `items` in February 2026 and restored some fields in December. Accept both.
- With shuffle on, Spotify may start a different track than asked. `SpotifyAppPlayer` turns shuffle off,
  starts the track by its URI (not its position), checks that it plays, and turns shuffle on again.
- Liked Songs has no playable context, so its tracks are sent as a list of at most 100.
- Search returns at most 10 results per page and 1000 in all, so the window loads pages until it is full.
- Spotify removed an artist's top tracks. An artist opens as a track search with `artist:Name`.
- The window handles keys before its controls do. New shortcuts must stay off while the search box has focus.

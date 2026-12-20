# AudioLab

AudioLab is a standalone digital audio workstation written in C# with [HartsyInference](https://github.com/HartsyAI/HartsyInference).
Run it locally or deploy it behind an authenticated reverse proxy. AudioLab owns its projects and lifecycle.

On a shared GPU, set `AudioLab__Transcription__SharedDevice=true` to require verified device admission.
Until a capacity probe is available, use `AudioLab__Transcription__Device=cpu` for shared setups.

## Read first

- [DESIGN.md](DESIGN.md): what AudioLab is, the architecture decisions, the open questions and the roadmap.
- [AGENTS.md](AGENTS.md): how work is done here and the code style, for people and for coding agents.

## Build

Requires the .NET 10 SDK.

```bash
dotnet restore
dotnet format AudioLab.slnx --no-restore --verify-no-changes
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
```

The build treats warnings and code-style violations as errors, and CI runs the same four commands.

## Run

The server builds and serves the UI. Start it and open <http://127.0.0.1:5280>:

```bash
dotnet run --project src/AudioLab.Server -c Release
```

Projects are stored under the user's local application data folder; `AudioLab__Storage__Root` names another folder, and
`--urls` another address. One server at a time holds a store folder.

## License

[MIT](LICENSE)

# Strat Journal

A Celeste mod for keeping and watching strats. Each strat is a CelesteTAS `.tas` file with
annotations in its comments (`#@ Text, …`, `#@ Speed, 0.25`, `#@ Pause, 2`, `#@ Check, window`).
The journal plays a strat through CelesteTAS and draws its annotations on the right frames.

- Design, plan and how to try it: [docs/strat-journal.md](docs/strat-journal.md)
- Build (copies the DLL into `bin/`): `dotnet build Source/StratJournal.csproj -c Release`
- Tests: `dotnet test Tests/Tests.csproj`

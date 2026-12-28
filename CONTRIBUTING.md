# Contributing to JobPilot

Bug reports, ideas and pull requests are welcome. For anything larger than a small fix, open an issue first so we can agree on the approach.

## Build and test

You need the .NET 10 SDK, plus the .NET 8 and 9 runtimes to run the tests on every framework.

```bash
dotnet build JobPilot.slnx                 # warnings are errors
dotnet test JobPilot.slnx                  # every framework
dotnet test JobPilot.slnx -f net10.0       # one framework
cd docs && npm ci && npm run docs:dev      # documentation
```

There is a sample app per scheduler in `samples/`. Stop a running sample before you build, because it locks its files.

## Ground rules

- **Only people an admin has added can sign in.** No sign-in method may create users.
- **The dashboard and API reach schedulers only through `JobService`**, which checks permissions. Don't call providers from anywhere else.
- **Core, Web and Abstractions stay scheduler-neutral.** Anything specific to one scheduler belongs in its provider package.
- **Colours come from `tokens.css`.** Inline `style` in `.razor` files may only set CSS variables; CI checks this.
- **Changes to screens start with a mockup** in the issue, agreed before the code changes.
- **Dependencies need an open source license** that works with MIT. TickerQ is held below 8.5, 9.5 and 10.5 because its license changed there.
- Add tests for what you change.

## Adding a scheduler

Read [Writing a provider](docs/reference/index.md). `src/JobPilot.Hangfire` shows a scheduler that keeps its own job history, and `src/JobPilot.Quartz` one that doesn't.

By contributing, you agree that your work is released under the [MIT License](LICENSE).

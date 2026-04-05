# What is JobPilot?

JobPilot is a powerful, unified .NET library designed to simplify background job management. It provides a common interface and dashboard for interacting with various job providers, including **TickerQ**, **Hangfire**, **Quartz**, and more.

## Why JobPilot?

Managing background jobs across different environments and engines can be repetitive. JobPilot abstracts these complexities, offering:

- **Common API**: Use the same code for job creation, triggering, and deletion regardless of the back-end runner.
- **Enhanced Visibility**: A built-in, premium dashboard to monitor job statuses, execution history, and scheduled tasks.
- **Powerful Workflows**: Support for recurring jobs and job chaining (A calls B on completion).
- **Extensible Architecture**: Easily add support for your own background runner or third-party libraries.

## Key Features

- **Standard .NET DI**: Register everything with familiar dependency injection patterns.
- **Fluent Dashboard**: A modern web interface built with Blazor and Microsoft Fluent UI.
- **Flexible Configuration**: Full control over job providers and application settings.
- **NuGet Ready**: Built to be consumed as a lightweight package for any .NET project.

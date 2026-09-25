# AutoCast

*From idea to upload, automatically.*

AutoCast is an AI-powered YouTube content operations platform. It is built as a workflow orchestrator: each research, scripting, media, review, and publishing stage is designed to be independently retryable, observable, and replaceable.

The current solution foundation uses .NET 10, Blazor with MudBlazor, PostgreSQL, Entity Framework Core, and ASP.NET Core Identity. See [the development guide](docs/DEVELOPMENT.md) for local setup, migrations, tests, and CI.

The Azure hosting target is **App Service** for the web app, with Azure Database for PostgreSQL. The planned background worker is not yet operational; when implemented it can run as a continuous WebJob on a paid Always On plan. See [Azure hosting notes](docs/DEVELOPMENT.md#azure-hosting) before deploying.

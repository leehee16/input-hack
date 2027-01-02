# Repository Guidelines

## Project Structure

`src/InputHack/` contains TabWindow, a Windows desktop app built with C# and WPF. XAML files define views, and `MainWindow.<Feature>.cs` partial classes organize behaviors such as shortcuts and alert sampling. `NativeMethods.cs` holds Win32 interop declarations. The app and installer use `src/InputHack/Assets/TabWindow.ico` when present.

`tests/InputHack.Tests/` contains xUnit tests. `scripts/Build-Installer.ps1` packages releases, and `.github/workflows/` defines the Windows build and tagged release jobs.

## Build, Test, and Development

Use the .NET 11 SDK from the repository root. CI uses 11.0.101. Run the WPF app on Windows with the WebView2 Runtime installed for web destinations.

- `dotnet build src/InputHack -c Release` builds the app and matches the CI build configuration.
- `dotnet run --project src/InputHack` launches the app locally.
- `dotnet test tests/InputHack.Tests -c Release` runs the xUnit suite locally.
- `./scripts/Build-Installer.ps1 -Version 0.1.0` creates the x64 installer and Velopack update files under `artifacts/releases/0.1.0/`. Use the intended package version and keep generated artifacts out of Git.

## Coding Style

Use four spaces in C#, file-scoped namespaces, PascalCase for types and methods, and `_camelCase` for private instance fields. Keep feature-specific window code in the corresponding partial class and pair views with their `.xaml.cs` code-behind. Follow the surrounding XAML formatting and preserve Korean UI text when editing views.

## Testing

Name test classes `<Type>Tests` and test methods after the behavior they verify, such as `TryMap_ClampsToImageBounds`. The test project links selected source files directly, so keep testable logic independent of WPF. Cover affected edge cases and manually check relevant Windows behavior when changing focus, shortcuts, or window placement. CI currently runs the Release build.

## Commits and Pull Requests

Use short, descriptive subjects. Recent history uses Korean summaries, sometimes with a scope such as `[sidebar]` and a related issue or PR number. In PRs, describe the behavior change, report verification, link related issues when applicable, and include screenshots for visible UI changes.

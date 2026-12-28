# Build from source

You need the .NET 10 SDK.

    dotnet test HighlightActions.slnx
    dotnet publish src/HighlightActions.App -c Release -o publish

The published copy needs the .NET 10 Desktop Runtime. Keep it in a folder that other accounts on the PC cannot change.

To build the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) and run:

    pwsh build/release.ps1 -SignScript <your signing script>

Without `-SignScript`, the installer is unsigned.

To make the pictures in `docs` again, install ffmpeg and run:

    dotnet run --project tools/Demo -- docs

To make the pictures of the installer again, run:

    dotnet run --project tools/Demo -- --installer installer/images

In PowerShell, `HighlightActions.exe --self-check | Out-String` lists the PowerToys tool, the default model and the number of actions it finds. Two tests call your real model. They run only when `HIGHLIGHTACTIONS_LIVE` is `1`.

The version, the publisher and the links on the **About** tab are in `Directory.Build.props`.

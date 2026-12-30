# Building from source

[Back to the README](../README.md)

You need the .NET 8 SDK.

```powershell
cd TouchThatDial
dotnet run -c Release
```

To get a single exe you can keep anywhere (needs the .NET 8 Desktop Runtime on the machine):

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Add `--self-contained true` instead if you want an exe that runs without any runtime installed
(about 150 MB).

Then turn on **Start with Windows** from the tray menu
([more on startup and shortcuts](configuration.md#start-with-windows-and-shortcuts)).

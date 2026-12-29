# ObFramework.Packages

This repository owns the editor extensions. Each release includes the shared C# sources it needs. Game projects do not reference the development projects here.

## Build and test

Run these commands from this repository with the .NET 8 SDK and runtime or a compatible SDK with the .NET 8 runtime installed.

~~~sh
dotnet build Core/ObFramework.Editor.Core -c Release
dotnet run --project Tests/Editor.Core.Smoke -c Release
~~~

The .NET Standard 2.1 library handles C# names, relative paths and static UI registrations. The smoke application also compiles the Unity templates without an engine installation. It checks managed generation only. Verify actual menus and generated scripts in each editor before release.

## Assemble release archives

Run ./build.ps1 from PowerShell to assemble the engine ZIP archives under dist/. Use ./build.ps1 -OutputDirectory <dir> to select a different output directory. Archive assembly requires no Framework checkout.

## Ownership

- `Core/ObFramework.Editor.Core` owns the shared sources. The project does not ship on NuGet.
- `Unity/com.obframework.editor/Editor/Core` owns Unity control mappings, template generation and Unity setup handling.
- `Godot/obframework-editor` owns scene inspection and window generation for Godot.

Keep the generated game files in the consuming project. Preserve the Unity metadata when assembling release files.

## IPC protocol maintenance

The editor release, CLI client and integration fixture use the same protocol. When changing Core/Status/ObfEditorStatus.cs, run ./export-status.ps1 -FrameworkRoot <framework-checkout> and include the regenerated client model and test host in the corresponding framework change. Use -Check to verify synchronization. These generated files allow an independent CLI build without a Packages checkout.

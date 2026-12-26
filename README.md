# Code-Piler

Drop in a .NET .exe or .dll, get back a Visual Studio project (.sln, .csproj, .cs, .resx, .xaml).

## Running it

Open `CodePiler.sln` in Visual Studio and hit F5, or:

    dotnet run --project src/CodePiler

Needs the .NET 10 SDK.

## What it deals with

- .NET Framework, .NET Core and .NET 5+ apps, including single-file ones
- WinForms (split into .cs and .Designer.cs) and WPF (.xaml)
- ConfuserEx: anti-tamper, compressor, control flow, constants, resources, call proxies
- Costura embedded dlls and Obfuscar strings
- Scrambled names get new ones guessed from how they're used

Nothing you load gets run. String decryptors and unpackers go through a small IL emulator instead.

## What it can't do

- Native C/C++ exes, there's no C# in there to get back
- VM based protectors, ConfuserEx's JIT anti-tamper and its x86 mode
- Original names once an obfuscator has thrown them out

## Layout

- `src/CodePiler` - the UI
- `src/CodePiler.Core` - loading, deobfuscation, project writing

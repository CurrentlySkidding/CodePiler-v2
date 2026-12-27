# Code-Piler (Fork)

Drop in a .NET .exe or .dll, get back a cleaned assembly or Visual Studio project (.sln, .csproj, .cs, .resx, .xaml).

## Running it

Open `CodePiler/CodePiler.sln` in Visual Studio and hit F5, or run the UI:

    dotnet run --project CodePiler/src/CodePiler

Or use the standalone CLI:

    dotnet run --project CodePiler/src/CodePiler.Cli -- <input.dll|exe> [output.dll|exe] [--no-rename] [--auto]

Needs the .NET 10 SDK.

## What it deals with

- .NET Framework, .NET Core and .NET 5+ apps, including single-file ones
- WinForms (split into .cs and .Designer.cs) and WPF (.xaml)
- ConfuserEx & generic obfuscators: anti-tamper (including `VirtualProtect`/`GetHINSTANCE` PE-patching fallback), compressor, control flow, constants (`Volatile.Read`/64-bit/double/constant-local folding), resources, `calli`/delegate-field call proxies, dead `Fault`/`Finally` traps
- Reverse-VM (`VmRecoverer`): recovers `DynamicMethod`/`DynamicILInfo`/`ILGenerator`/`Delegate.CreateDelegate`-hidden method bodies back into real IL, detects switch-based bytecode VM dispatchers, and devirtualizes 0-arg/constant-arg VM calls
- Costura embedded dlls and Obfuscar strings
- Scrambled names get new ones guessed from how they're used

Nothing you load gets run. String decryptors, DynamicMethod builders, and unpackers go through a sandboxed IL emulator instead.

## What it can't do

- Native C/C++ exes, there's no C# in there to get back
- Full CFG lifting for complex multi-branch VM-virtualized methods with runtime arguments, ConfuserEx's JIT anti-tamper, and x86 mode
- Original names once an obfuscator has thrown them out

## Layout

- `CodePiler/src/CodePiler` - the WinForms UI
- `CodePiler/src/CodePiler.Cli` - standalone CLI
- `CodePiler/src/CodePiler.Core` - loading, IL emulation, reverse-VM, deobfuscation, project writing

## Credits

- Original **Code-Piler** by its MIT-licensed upstream author
- Fork upgrades (Reverse-VM, `DynamicMethod`/`DynamicILInfo` recovery, `calli`/delegate proxy inlining, 64-bit constant folding, PE anti-tamper fallback, and `CodePiler.Cli`) by **CurrentlySkidding** and **Gemini**

# -NGENUITY-Shutdown-Fix
Mono.Cecil patch for HyperX NGENUITY 3.3.1.0 shutdown issues
# HyperX NGENUITY Shutdown Fix

An unofficial Mono.Cecil-based patcher for HyperX NGENUITY 3.3.1.0, designed to prevent the HyperX audio engine from restarting during Windows shutdown. made with CHATGPT 

## The problem

Some HyperX NGENUITY users experience a Windows shutdown error:

`hxn-srv-audio-engine.exe - Application Error (0xc0000142)`

This project attempts to address the issue by preventing the audio engine launcher from restarting while NGENUITY is shutting down.

## Compatibility

- **Target application:** HyperX NGENUITY
- **Tested assembly version:** 3.3.1.0
- **Programming language:** C#
- **Patching library:** Mono.Cecil 0.11.6
- **Build requirement:** .NET 10 SDK
- **Operating system:** Windows

Compatibility with other NGENUITY versions has not been established.

## How it works

The patcher modifies selected methods in `NGENUITY.dll`:

- `OnDesktopShutdownRequested`
- `OnDesktopExit`
- `OnLauncherExited`
- `StartAsync`
- The asynchronous state machine associated with `StartAsync`

It introduces a shutdown guard to prevent the audio engine from being restarted while the application is exiting.

The patch is intended to preserve normal audio-engine startup during regular application use.

## Building

1. Install the .NET 10 SDK.
2. Clone or download this repository.
3. Obtain your own legitimate copy of `NGENUITY.dll` from your NGENUITY installation.
4. Place it in a separate input folder.
5. Build and run the patcher using:

```powershell
dotnet run -- "PATH_TO_ORIGINAL_NGENUITY.dll" "PATH_TO_OUTPUT_PATCHED.dll"
```

The patcher uses Mono.Cecil to modify the assembly.

## Installation

**Important: Back up your original `NGENUITY.dll` before making any changes.**

1. Completely close HyperX NGENUITY.
2. Back up the original `NGENUITY.dll`.
3. Run the patcher against your own DLL.
4. Verify that the patched DLL was generated successfully.
5. Replace the original DLL with the patched version.
6. Start NGENUITY and test your microphone and audio effects.
7. Test Windows shutdown.

If anything goes wrong, restore your original DLL backup.

## Disclaimer

This is an unofficial community project.

It is not affiliated with, endorsed by, or supported by HyperX or HP.

Use at your own risk. Modifying application files may cause unexpected behavior or be undone by application updates.

This repository does not include HyperX proprietary DLLs or application files. Users must obtain their own legitimate copies.

## Third-party software

This project uses [Mono.Cecil](https://github.com/jbevain/cecil), licensed under the MIT License.

## License

The original patcher source code in this repository is licensed under the MIT License.

This license does not apply to HyperX NGENUITY or other third-party software.

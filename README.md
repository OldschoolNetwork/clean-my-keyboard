# Clean My Keyboard

A small Windows utility for cleaning a keyboard, a mouse, or both. Select the devices and a duration of 15, 30, 45, or 60 seconds, then click **Начать уборку**. The app gives you three seconds to release any held keys or buttons.

Input returns when the timer ends. **Ctrl+Alt+F10** ends a session early. The pause applies to ordinary Windows desktop input. Apps using Raw Input can still receive device events.

Download the portable EXE from [Oldschool Network](https://oldschoolnetwork.online/clean-my-keyboard/) or the [GitHub release](https://github.com/OldschoolNetwork/clean-my-keyboard/releases/tag/v1.0.0). Windows 10 and 11 include the .NET Framework runtime. Windows 11 applies the Mica backdrop when supported.

## Build

From PowerShell, run `./Build.ps1`. The script uses the Windows .NET Framework C# compiler and writes `publish/CleanMyKeyboard.exe`.

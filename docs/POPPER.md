# PinUP Popper – v0.1 prototype

The executable supports `--cabinet` and otherwise starts the desktop view. No existing Popper scripts are modified.

1. Download/extract the Windows x64 build into a directory you control, e.g. C:\vPinball\VPinPerformanceAI.
2. Start VPinPerformanceAI.exe in desktop mode once. Set a custom table directory and select the actual playfield. Configure your four keyboard-encoder buttons.
3. In Popper, configure a separate custom emulator/application entry, following the official emulator guide: https://www.nailbuster.com/wikipinup/doku.php?id=emulators
4. Use the executable with argument `--cabinet` and wait for it to exit before returning to Popper. Example batch command (adjust path):
   ```bat
   start "" /wait "C:\vPinball\VPinPerformanceAI\VPinPerformanceAI.exe" --cabinet
   ```
5. Left/right Shift move selection, Enter confirms, Escape returns or exits from home. Remap these to cabinet buttons. Only keyboard/keyboard-encoder input is currently implemented. Do not claim joystick/HID support yet.
6. Test focus return and screen placement. Existing Popper launch/close scripts and media remain untouched.

The window does not use global keyboard hooks, change VPX settings, start tables or record FPS yet. Backglass and DMD integration, robust mixed-DPI/rotation, direct joystick mapping, Popper session integration, and in-cabinet custom path selection are future work. An already running instance causes the second process to exit; close the desktop version before launching Cabinet Mode. A physical cabinet is required for acceptance.

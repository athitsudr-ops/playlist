# Playlist · เพลย์ลิสต์

A Windows launcher that puts your emulators and installed Steam games in one monochrome liquid-glass window.
แอป Windows ที่รวมอีมูเลเตอร์และเกม Steam ที่ติดตั้งไว้ในหน้าต่างเดียว

## ภาษาไทย

**ติดตั้ง:** ดาวน์โหลด `PlaylistSetup.exe` จากหน้า Releases แล้วเปิด ไม่ต้องใช้สิทธิ์ผู้ดูแลระบบ
ไฟล์ยังไม่ได้ลงลายเซ็นดิจิทัล Windows SmartScreen จึงอาจเตือนก่อนเปิด

- รองรับ Game Boy, GBC, GBA, DS, 3DS, NES, N64, PS1, PS2, PSP และเกม Steam
- ค้นหาภาพปกให้อัตโนมัติ และอัพสเกลปกด้วย AI ในเครื่อง (ต้องมีการ์ดจอที่รองรับ Vulkan)
- ใช้เมาส์ คีย์บอร์ด หรือจอย (DualSense, DualShock 4, XInput และอื่นๆ) และตั้งปุ่มเองได้
- ภาษาไทยและอังกฤษ ธีมมืดและสว่าง เพลงประกอบและเสียงเอฟเฟกต์

ไม่มีเกม ไฟล์ BIOS หรืออีมูเลเตอร์แถมมา ใช้ไฟล์เกมและ BIOS ที่คุณมีสิทธิ์ใช้เท่านั้น
ติดตั้งอีมูเลเตอร์ได้จากหน้าการตั้งค่าของแอป (ผ่าน winget)

## English

**Install:** download `PlaylistSetup.exe` from Releases and open it. No administrator rights needed.
The file is not signed, so Windows SmartScreen may warn before opening it.

- Game Boy, GBC, GBA, DS, 3DS, NES, N64, PS1, PS2, PSP and Steam
- Finds covers automatically and enlarges them with AI on your PC (needs a Vulkan graphics card)
- Mouse, keyboard or controller (DualSense, DualShock 4, XInput and others) with your own key bindings
- Thai and English, dark and light, ambient music and interface sounds

Games, BIOS files and emulators are not included. Use only games and BIOS files you have the right to use.
The app can install the emulators from its settings (through winget).

**What goes online:** cover lookups go to the libretro thumbnail collection on GitHub and, for Steam games, to Steam's
image server. Nothing else is sent, and automatic covers can be switched off in the settings.

## Build

Windows 10 or 11 is enough; the C# compiler that ships with .NET Framework 4 is used.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1               # Playlist.exe
powershell -ExecutionPolicy Bypass -File setup\build-setup.ps1   # dist\PlaylistSetup.exe
```

To include the cover upscaler in the setup, put the Windows release of
[Real-ESRGAN-ncnn-vulkan](https://github.com/xinntao/Real-ESRGAN) in `tools\realesrgan`.

Third-party work and licences: [THIRD-PARTY.txt](THIRD-PARTY.txt).

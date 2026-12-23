# Playlist.

A Windows launcher that puts your emulators and installed Steam games in one monochrome liquid-glass window.
แอป Windows ที่รวมอีมูเลเตอร์และเกม Steam ที่ติดตั้งไว้ในหน้าต่างเดียว

## Screenshots · ภาพหน้าจอ

The games and covers in these pictures are made up.
เกมและปกในภาพเป็นของสมมติ

**Home · หน้าหลัก**
![Home page](docs/home.png)

**Collection as covers · คลังเกมแบบเรียงปก**
![Collection as a row of covers](docs/covers.png)

**Collection as a grid, light theme · คลังเกมแบบตาราง ธีมสว่าง**
![Collection as a grid in the light theme](docs/grid.png)

**Controls · ตั้งค่าปุ่ม**
![Control settings](docs/controls.png)
## ภาษาไทย

**ติดตั้ง:** ดาวน์โหลด `PlaylistSetup.exe` จากหน้า Releases แล้วเปิด ไม่ต้องใช้สิทธิ์ผู้ดูแลระบบ
ไฟล์ยังไม่ได้ลงลายเซ็นดิจิทัล Windows SmartScreen จึงอาจเตือนก่อนเปิด

- รองรับ Game Boy, GBC, GBA, DS, 3DS, NES, N64, PS1, PS2, PSP และเกม Steam
- หมวด PC: เพิ่มไฟล์ .exe หรือ shortcut เป็นเกม เลือกปกเอง และระบุชื่อ process ได้สำหรับเกมที่เปิดผ่าน launcher
- เลือกเกมจากปกเรียงแบบ iPod หรือสลับเป็นตาราง
- จัดเรียง นำออก หรือเพิ่มเครื่องเกมเองได้ในการตั้งค่า ใช้กับอีมูเลเตอร์ใดก็ได้
- หน้าเบราว์เซอร์พร้อมทางลัด เปิดเว็บในแอปได้เลย หรือเลือกเบราว์เซอร์อื่นเอง
- เชื่อมบัญชี Steam ด้วย Web API key ของคุณเอง เพื่อดูเกมทั้งหมดในบัญชี ติดตั้งเกม และดู achievement (ไม่บังคับ)
- ติดตั้งเกม Steam โดยเลือกที่เก็บใน Playlist และดูสถานะได้ ส่วนเกมที่มีข้อตกลงการใช้งานจะติดตั้งผ่านหน้าต่างของ Steam และถอนการติดตั้งได้จากเมนูของเกม
- ค้นหาภาพปกให้อัตโนมัติ และอัพสเกลปกด้วย AI ในเครื่อง (ต้องมีการ์ดจอที่รองรับ Vulkan)
- ใช้เมาส์ คีย์บอร์ด หรือจอย (DualSense, DualShock 4, XInput และอื่นๆ) และตั้งปุ่มเองได้
- เกม Nintendo DS ใช้แทร็กแพดของ DualSense และ DualShock 4 เป็นปากกาได้: ลากเพื่อเลื่อน กดค้างเพื่อแตะ
- จอย XInput, DualSense และ DualShock 4 สั่นเบาๆ เมื่อเลื่อนและกดยืนยัน ปิดได้ในการตั้งค่า
- พรีเซ็ตกราฟิกสำหรับ DuckStation, PCSX2 และ PPSSPP สำรองค่าเดิมก่อนแก้ และคืนค่าเดิมได้
- ภาษาไทยและอังกฤษ ธีมมืดและสว่าง เพลงประกอบและเสียงเอฟเฟกต์
- สำรองคลังเกมและเซฟของอีมูเลเตอร์อัตโนมัติที่ `Documents\Playlist Backup` เก็บ 10 ชุดล่าสุด และกู้คืนได้จากการตั้งค่า
- เชื่อมบัญชี RetroAchievements ด้วย Web API key ของคุณเอง เพื่อดู achievement ของเกมอีมูเลเตอร์ (ไม่บังคับ)
- พักหน้าจอเป็นปกเกมที่ลงไว้ในเครื่องทีละเกมเมื่อไม่ได้ใช้
- โหมด Full console: ปิด Windows Explorer ระหว่างใช้ Playlist และเปิดกลับเมื่อปิดโปรแกรม
- เลือกไฟล์เกม เชื่อมต่อ Wi-Fi และจับคู่อุปกรณ์ Bluetooth ด้วยจอยได้จากในแอป

### สเปกขั้นต่ำ

| | ขั้นต่ำ | แนะนำ |
|---|---|---|
| Windows | Windows 10 เวอร์ชัน 1903 แบบ 64 บิต | Windows 11 |
| .NET Framework | 4.8 (มีใน Windows ตั้งแต่ 1903) | 4.8 ขึ้นไป |
| หน่วยความจำ | 4 GB (ตัวแอปใช้ราว 350 MB) | 8 GB |
| การ์ดจอ | รองรับ DirectX 9 | รองรับ Pixel Shader 3.0 สำหรับเอฟเฟกต์กระจกเต็มรูปแบบ และ Vulkan สำหรับอัพสเกลปก |
| หน้าจอ | 1280 x 720 | 1920 x 1080 |
| พื้นที่ว่าง | 200 MB ไม่รวมเกมและอีมูเลเตอร์ | |

- เปิดเว็บในแอปต้องมี Microsoft WebView2 Runtime (มากับ Windows 11) ถ้าไม่มี จะเปิดในเบราว์เซอร์หลักแทน
- ใช้อินเทอร์เน็ตเฉพาะการค้นหาปก อัปเดต หน้าเบราว์เซอร์ และการเชื่อมบัญชี
- นี่คือสเปกของตัว Playlist เกมและอีมูเลเตอร์แต่ละตัวต้องการมากกว่านี้ โดยเฉพาะ PS2 และ 3DS
- ค่าหน่วยความจำ การ์ดจอ และพื้นที่ขั้นต่ำเป็นค่าประมาณ ยังไม่ได้ทดสอบบนเครื่องสเปกต่ำ
**อัปเดต:** เมื่อมีเวอร์ชันใหม่ ปุ่มอัปเดตจะขึ้นที่แถบด้านซ้าย กดครั้งเดียว แอปจะดาวน์โหลด ติดตั้ง และเปิดใหม่เอง หรือตรวจเองที่ การตั้งค่า > ทั่วไป > อัปเดต

ไม่มีเกม ไฟล์ BIOS หรืออีมูเลเตอร์แถมมา ใช้ไฟล์เกมและ BIOS ที่คุณมีสิทธิ์ใช้เท่านั้น
ติดตั้งอีมูเลเตอร์ได้จากหน้าการตั้งค่าของแอป (ผ่าน winget)

## English

**Install:** download `PlaylistSetup.exe` from Releases and open it. No administrator rights needed.
The file is not signed, so Windows SmartScreen may warn before opening it.

- Game Boy, GBC, GBA, DS, 3DS, NES, N64, PS1, PS2, PSP and Steam
- PC games: add an .exe or a shortcut, choose the cover, and name the process of a game that opens through its own launcher
- Flip through your games as a row of covers, like the album covers on an iPod, or switch to a grid
- Reorder or remove systems in the settings, and add your own with any emulator
- A browser page with shortcuts; websites open inside the app, or in another browser you choose
- Connect your Steam account with your own Web API key to see every game you own, install them and see achievements (optional)
- Install Steam games by choosing the place in Playlist, and follow the progress there; games with a licence agreement go through Steam's own window. Uninstall them from the game's menu
- Finds covers automatically and enlarges them with AI on your PC (needs a Vulkan graphics card)
- Mouse, keyboard or controller (DualSense, DualShock 4, XInput and others) with your own key bindings
- In Nintendo DS games the touchpad of a DualSense or DualShock 4 is the stylus: move to point, press and hold to touch
- Light vibration when moving and selecting on XInput controllers, DualSense and DualShock 4; it can be switched off
- Graphics presets for DuckStation, PCSX2 and PPSSPP; your settings are copied first and can be restored
- Thai and English, dark and light, ambient music and interface sounds
- Backs up your library and emulator saves by itself to `Documents\Playlist Backup`, keeps the last 10 and restores them from the settings
- Connect RetroAchievements with your own Web API key to see achievements for emulator games (optional)
- A screensaver that shows your installed games one cover at a time when nothing is pressed
- Full console mode: closes Windows Explorer while Playlist is open and brings it back when it closes
- Choose game files, join Wi-Fi networks and pair Bluetooth devices with the controller, inside the app

### Minimum requirements

| | Minimum | Recommended |
|---|---|---|
| Windows | Windows 10 version 1903, 64-bit | Windows 11 |
| .NET Framework | 4.8 (part of Windows since 1903) | 4.8 or newer |
| Memory | 4 GB (the app itself uses about 350 MB) | 8 GB |
| Graphics | DirectX 9 | Pixel Shader 3.0 for the full glass effect, and Vulkan for enlarging covers |
| Screen | 1280 x 720 | 1920 x 1080 |
| Free space | 200 MB, without games and emulators | |

- Opening websites inside the app needs the Microsoft WebView2 Runtime (included in Windows 11). Without it they open in your default browser.
- The internet is only used for covers, updates, the browser page and connected accounts.
- These are for Playlist itself. Games and emulators need more, PS2 and 3DS above all.
- The minimum memory, graphics and free space are estimates; they have not been tested on a low-end PC.
Games, BIOS files and emulators are not included. Use only games and BIOS files you have the right to use.
The app can install the emulators from its settings (through winget).

**Updating:** when there is a new version, an update button appears at the bottom of the list on the left. Press it once: the app downloads it, installs it and opens again. You can also check in Settings > General > Updates.

**What goes online:** cover lookups go to the libretro thumbnail collection on GitHub and, for Steam games, to Steam's
image server. The app asks GitHub for the newest release when it opens and when you press the update button; it installs nothing by itself. If you connect a Steam account, your key and account number go to
Steam's Web API, and to nobody else, to read your games and achievements; achievement pictures come from Steam's image server. The key is kept encrypted on your PC (`data\steam.key`). If you connect RetroAchievements, your user name and key go to that site, and to nobody else, to read its game lists and your achievements; the pictures come from its image server. That key is kept the same way (`data\retro.key`). Backups stay on your PC and hold no keys. Text typed on the browser page that is not an address is searched with Google. Websites you open inside the app run in Microsoft WebView2, which keeps their cookies and sign-ins in `data\web` and may contact Microsoft like Edge does, for example to check for dangerous sites; "Clear browsing data" deletes them. Nothing else is sent by the app. The check when opening and automatic covers can be switched off in the settings.

## Emulators · อีมูเลเตอร์

Install them from the app's settings, or download them yourself from their official pages.
ติดตั้งจากหน้าการตั้งค่าของแอป หรือดาวน์โหลดเองจากหน้าทางการ

| Emulator | System | Download |
|---|---|---|
| mGBA | Game Boy, GBC, GBA | <https://mgba.io/downloads.html> |
| melonDS | Nintendo DS | <https://melonds.kuribo64.net/downloads.php> |
| Azahar | Nintendo 3DS | <https://github.com/azahar-emu/azahar/releases> |
| Mesen | NES | <https://github.com/SourMesen/Mesen2/releases> |
| Project64 | Nintendo 64 | <https://www.pj64-emu.com/windows-downloads> |
| DuckStation | PlayStation | <https://github.com/stenzek/duckstation/releases> |
| PCSX2 | PlayStation 2 | <https://pcsx2.net/downloads/> |
| PPSSPP | PSP | <https://www.ppsspp.org/download/> |

## BIOS and extra files · BIOS และไฟล์เพิ่ม

BIOS files are copyrighted, so they are not included or linked here. These official pages explain how to copy them from your own console.
ไฟล์ BIOS มีลิขสิทธิ์ จึงไม่มีให้โหลดที่นี่ หน้าทางการเหล่านี้อธิบายวิธีดึงจากเครื่องของคุณเอง

| Emulator | Needs · ต้องใช้ | Page |
|---|---|---|
| DuckStation | PS1 BIOS, in `%LOCALAPPDATA%\DuckStation\bios` | <https://github.com/stenzek/duckstation> |
| DuckStation | Visual C++ runtime, only if Windows reports a missing `vcruntime140_1.dll` | <https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist> |
| PCSX2 | PS2 BIOS, in `Documents\PCSX2\bios` | <https://pcsx2.net/docs/setup/bios/> |
| Azahar | System files, some games only | <https://github.com/azahar-emu/azahar/wiki/Dumping-System-Files> |
| Azahar | Artic Setup Tool, runs on the 3DS to transfer them | <https://github.com/azahar-emu/ArticSetupTool/releases> |
| melonDS | DS BIOS and firmware, only for the DS start screen and DSi mode | <https://github.com/melonDS-emu/melonDS> |
| mGBA, Mesen, Project64, PPSSPP | Nothing · ไม่ต้องใช้ | |

## Build

Windows 10 or 11 is enough; the C# compiler that ships with .NET Framework 4 is used.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1               # Playlist.exe
powershell -ExecutionPolicy Bypass -File setup\build-setup.ps1   # dist\PlaylistSetup.exe
```

To include the cover upscaler in the setup, put the Windows release of
[Real-ESRGAN-ncnn-vulkan](https://github.com/xinntao/Real-ESRGAN) in `tools\realesrgan`.

Third-party work and licences: [THIRD-PARTY.txt](THIRD-PARTY.txt).

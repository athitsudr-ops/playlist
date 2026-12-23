using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace EmuLauncher
{
    // The English text is the key; Thai is looked up here. A missing entry simply shows in English.
    public class L : INotifyPropertyChanged
    {
        public static readonly L Current = new L();
        public string Lang { get; private set; }
        public event PropertyChangedEventHandler PropertyChanged;

        L() { Lang = "th"; }

        public static bool Thai { get { return Current.Lang == "th"; } }

        public static void Set(string lang)
        {
            Current.Lang = lang == "en" ? "en" : "th";
            var h = Current.PropertyChanged;
            if (h != null) h(Current, new PropertyChangedEventArgs("Lang"));
        }

        public static string T(string text)
        {
            string thai;
            return Thai && text != null && Table.TryGetValue(text, out thai) ? thai : text;
        }

        public static string F(string text, params object[] args) { return string.Format(T(text), args); }

        // A number with its noun: "3 games" or the Thai classifier.
        public static string N(int n, string noun) { return n + " " + (Thai ? T(noun) : noun + (n == 1 ? "" : "s")); }

        static readonly Dictionary<string, string> Table = new Dictionary<string, string>
        {
            // nouns used with a number
            { "game", "เกม" }, { "system", "เครื่อง" }, { "file", "ไฟล์" }, { "item", "รายการ" }, { "cover", "ปก" }, { "download", "รายการ" },

            // window and navigation
            { "Playlist", "เพลย์ลิสต์" },
            { "View: covers", "มุมมอง: ปกเรียง" }, { "View: grid", "มุมมอง: ตาราง" },
            { "Updates", "อัปเดต" }, { "Check for updates", "ตรวจหาอัปเดต" }, { "Update now", "อัปเดตเลย" }, { "This version", "เวอร์ชันนี้" }, { "Download page", "หน้าดาวน์โหลด" },
            { "Looking for a new version...", "กำลังตรวจหาเวอร์ชันใหม่..." }, { "You have the latest version.", "คุณใช้เวอร์ชันล่าสุดอยู่แล้ว" },
            { "Version {0} is available ({1} MB). Updating closes the app and opens it again. Your library, games and emulators stay as they are.", "มีเวอร์ชัน {0} ({1} MB) แอปจะปิดแล้วเปิดใหม่เองเมื่ออัปเดต คลังเกม ไฟล์เกม และอีมูเลเตอร์ยังอยู่เหมือนเดิม" },
            { "The update could not be checked: {0}", "ตรวจหาอัปเดตไม่ได้: {0}" }, { "Downloading... {0}%", "กำลังดาวน์โหลด... {0}%" },
            { "Close the game first, then update.", "ปิดเกมก่อนแล้วค่อยอัปเดต" }, { "The update did not work: {0}", "อัปเดตไม่สำเร็จ: {0}" },
            { "The downloaded file is damaged. Try again.", "ไฟล์ที่ดาวน์โหลดเสียหาย ลองอีกครั้ง" }, { "The new version has no setup file that can be checked.", "เวอร์ชันใหม่ไม่มีไฟล์ติดตั้งที่ตรวจสอบได้" },
            { "Browser", "เบราว์เซอร์" }, { "Search the web or type an address", "ค้นหาในเว็บหรือพิมพ์ที่อยู่เว็บ" }, { "Shortcuts", "ทางลัด" }, { "Add shortcut", "เพิ่มทางลัด" },
            { "No shortcuts yet. Add the websites you use most.", "ยังไม่มีทางลัด เพิ่มเว็บที่ใช้บ่อยไว้ที่นี่ได้" }, { "Open websites with", "เปิดเว็บด้วย" }, { "Choose another", "เลือกโปรแกรมอื่น" }, { "Windows default", "ค่าเริ่มต้นของ Windows" },
            { "In this app, pages open right here and keep their own sign-ins. Another browser opens in its own window, with the sign-ins, bookmarks and extensions you have there.", "เลือกในแอปนี้ เว็บจะเปิดตรงนี้เลยและจำการล็อกอินแยกของตัวเอง เลือกเบราว์เซอร์อื่น เว็บจะเปิดในหน้าต่างของตัวนั้น พร้อมการล็อกอิน บุ๊กมาร์ก และส่วนขยายที่มีอยู่" },
            { "In this app", "ในแอปนี้" }, { "Forward", "ไปข้างหน้า" }, { "Reload", "โหลดใหม่" }, { "Stop", "หยุดโหลด" }, { "Close the page and show the shortcuts", "ปิดหน้าเว็บและกลับไปที่ทางลัด" },
            { "Open in the Windows default browser", "เปิดในเบราว์เซอร์เริ่มต้นของ Windows" }, { "Add to the shortcuts", "เพิ่มในทางลัด" }, { "Remove from the shortcuts", "นำออกจากทางลัด" }, { "Opening the page...", "กำลังเปิดหน้าเว็บ..." },
            { "The browser inside the app could not start, so the page was opened outside. {0}", "เบราว์เซอร์ในแอปเปิดไม่ได้ จึงเปิดเว็บข้างนอกแทน {0}" }, { "The page stopped working and was closed. Open it again to continue.", "หน้าเว็บหยุดทำงานและถูกปิดไป เปิดอีกครั้งเพื่อใช้ต่อ" },
            { "Clear browsing data", "ล้างข้อมูลการท่องเว็บ" }, { "Clear browsing data?", "ล้างข้อมูลการท่องเว็บไหม" }, { "Clear", "ล้าง" }, { "The browsing data was cleared.", "ล้างข้อมูลการท่องเว็บแล้ว" }, { "The browsing data could not be cleared: {0}", "ล้างข้อมูลการท่องเว็บไม่ได้: {0}" },
            { "Cookies, sign-ins, history and saved files of the browser inside this app are deleted. Your other browsers and the shortcuts stay as they are.", "คุกกี้ การล็อกอิน ประวัติ และไฟล์ที่เก็บไว้ของเบราว์เซอร์ในแอปนี้จะถูกลบ เบราว์เซอร์อื่นและทางลัดยังอยู่เหมือนเดิม" },
            { "Choose a browser program", "เลือกโปรแกรมเบราว์เซอร์" }, { "{0} was removed from the shortcuts.", "นำ {0} ออกจากทางลัดแล้ว" }, { "The chosen browser is no longer there, so the Windows default was used.", "ไม่พบเบราว์เซอร์ที่เลือกไว้ จึงเปิดด้วยค่าเริ่มต้นของ Windows" },
            { "Add a shortcut", "เพิ่มทางลัด" }, { "Type the address of a website, for example youtube.com", "พิมพ์ที่อยู่เว็บ เช่น youtube.com" }, { "That is not a web address. Try something like youtube.com", "นี่ไม่ใช่ที่อยู่เว็บ ลองพิมพ์แบบ youtube.com" },
            { "Name of the shortcut", "ชื่อทางลัด" }, { "Next", "ถัดไป" },
            { "Update to {0}", "อัปเดตเป็น {0}" }, { "Look for a new version when the app opens", "ตรวจหาเวอร์ชันใหม่เมื่อเปิดแอป" },
            { "Create game folder", "สร้างโฟลเดอร์เกม" }, { "Create folder", "สร้างโฟลเดอร์" }, { "Create a game folder", "สร้างโฟลเดอร์เก็บเกม" }, { "Create", "สร้าง" },
            { "Makes a folder for each system inside: {0}. Put your games in them. Files that are already there stay as they are.", "ข้างในจะมีโฟลเดอร์แยกตามเครื่อง: {0} ใส่เกมลงในโฟลเดอร์ของเครื่องนั้นได้เลย ไฟล์ที่มีอยู่แล้วจะไม่ถูกแตะ" },
            { "Choose where to create the folder", "เลือกที่ที่จะสร้างโฟลเดอร์" }, { "Enter a full path, for example D:\\Games", "ใส่ที่อยู่โฟลเดอร์แบบเต็ม เช่น D:\\Games" }, { "Choose a folder, not a whole drive.", "เลือกเป็นโฟลเดอร์ ไม่ใช่ทั้งไดรฟ์" },
            { "The folder could not be created: {0}", "สร้างโฟลเดอร์ไม่ได้: {0}" }, { "{0} is ready. Put your games in it, then press Scan again.", "สร้าง {0} แล้ว ใส่เกมลงไปแล้วกดสแกนอีกครั้ง" },
            { "Add files", "เพิ่มไฟล์" },
            { "Add game folder", "เพิ่มโฟลเดอร์เกม" },
            { "Close", "ปิด" },
            { "Language", "ภาษา" }, { "Theme", "ธีม" }, { "Dark", "มืด" }, { "Light", "สว่าง" },
            { "Shutdown options", "ตัวเลือกการปิดเครื่อง" }, { "Back to desktop", "กลับไปทำงาน" }, { "Close Playlist", "ปิด Playlist" }, { "Sleep", "Sleep" }, { "Restart", "รีสตาร์ต" }, { "Shut down", "ปิดเครื่อง" },
            { "Restart the PC?", "รีสตาร์ตเครื่องไหม?" }, { "Shut down the PC?", "ปิดเครื่องไหม?" },
            { "Open programs will be closed. Windows tells you first if one of them has unsaved work.", "โปรแกรมที่เปิดอยู่จะถูกปิด ถ้ามีงานที่ยังไม่บันทึก Windows จะเตือนก่อน" },
            { "{0} is still open. Save your progress in the game first.", "{0} ยังเปิดอยู่ บันทึกความคืบหน้าในเกมก่อน" }, { "Windows could not do that: {0}", "Windows ทำคำสั่งนี้ไม่ได้: {0}" },
            { "Volume: {0}%", "ระดับเสียง: {0}%" }, { "Volume: {0}%, muted", "ระดับเสียง: {0}% ปิดเสียงอยู่" }, { "Windows volume", "ระดับเสียงของ Windows" }, { "Mute", "ปิดเสียง" },
            { "off", "ปิดอยู่" }, { "on", "เปิดอยู่" }, { "connected", "เชื่อมต่อแล้ว" }, { "not connected", "ยังไม่ได้เชื่อมต่อ" },
            { "PC battery: {0}%", "แบตเตอรี่เครื่อง: {0}%" }, { "PC battery: {0}%, plugged in", "แบตเตอรี่เครื่อง: {0}% เสียบสายอยู่" },
            { "Controller battery: {0}", "แบตเตอรี่จอย: {0}" }, { "Controller battery: {0}, charging", "แบตเตอรี่จอย: {0} กำลังชาร์จ" },
            { "empty", "ใกล้หมด" }, { "low", "ต่ำ" }, { "medium", "ปานกลาง" }, { "full", "เต็ม" },
            { "Search your games", "ค้นหาเกมของคุณ" },
            { "Your space", "พื้นที่ของคุณ" },
            { "Systems", "เครื่องเกม" },
            { "Home", "หน้าแรก" }, { "Collection", "คลังเกม" }, { "Settings", "การตั้งค่า" },
            { "{0} is already open.", "{0} เปิดอยู่แล้ว" },
            { "{0} ran into a problem", "{0} พบปัญหา" },

            // home
            { "Welcome", "ยินดีต้อนรับ" },
            { "Add your first games", "เพิ่มเกมแรกของคุณ" },
            { "Drop a folder or game files anywhere in this window. Each game is sorted by system automatically.", "ลากโฟลเดอร์หรือไฟล์เกมมาวางในหน้าต่างนี้ได้เลย ระบบจะแยกตามเครื่องให้อัตโนมัติ" },
            { "Choose a folder", "เลือกโฟลเดอร์" },
            { "Now playing", "กำลังเล่น" }, { "Continue playing", "เล่นต่อ" }, { "Ready to play", "พร้อมเล่น" },
            { "Playing", "กำลังเล่น" }, { "Continue", "เล่นต่อ" }, { "Play", "เล่น" },
            { "on this game", "ที่เล่นเกมนี้" }, { "in your collection", "เกมในคลัง" },
            { "Your games", "เกมของคุณ" }, { "See all", "ดูทั้งหมด" },
            { "Emulators", "อีมูเลเตอร์" }, { "{0} of {1} ready", "พร้อมใช้ {0} จาก {1}" },
            { "All systems can play", "เล่นได้ครบทุกเครื่อง" }, { "Missing: {0}", "ยังไม่มี: {0}" }, { "Manage", "จัดการ" },
            { "Recently played", "เล่นล่าสุด" }, { "Games you play will show up here.", "เกมที่คุณเล่นจะแสดงที่นี่" },

            // collection
            { "Games", "เกม" }, { "All games", "ทั้งหมด" }, { "Favorites", "รายการโปรด" }, { "Played", "เคยเล่น" },
            { "Sort: last played", "เรียงตาม: เล่นล่าสุด" }, { "Sort: title", "เรียงตาม: ชื่อเกม" },
            { "{0} across {1}", "{0} จาก {1}" }, { "{0} · runs on {1}", "{0} · เล่นด้วย {1}" },
            { "No games match \"{0}\"", "ไม่พบเกมที่ตรงกับ \"{0}\"" },
            { "Try fewer letters, or search the whole Collection.", "ลองพิมพ์ให้สั้นลง หรือค้นหาจากคลังเกมทั้งหมด" },
            { "No favorites here yet", "ยังไม่มีเกมโปรด" }, { "Select a game and press the star to keep it close.", "เลือกเกมแล้วกดรูปดาวเพื่อเก็บไว้ที่นี่" },
            { "Nothing played here yet", "ยังไม่มีเกมที่เคยเล่น" }, { "Games you start will be listed here.", "เกมที่คุณเปิดเล่นจะแสดงที่นี่" },
            { "Your collection is empty", "คลังเกมยังว่างอยู่" }, { "No {0} games yet", "ยังไม่มีเกม {0}" },
            { "File not found", "ไม่พบไฟล์" }, { "{0} in total", "รวม {0}" },
            { "Not played yet", "ยังไม่เคยเล่น" }, { "Played {0}", "เล่นล่าสุด {0}" },

            // times
            { "under 1 min", "ไม่ถึง 1 นาที" }, { "{0} min", "{0} นาที" }, { "{0} h {1} min", "{0} ชม. {1} นาที" },
            { "just now", "เมื่อสักครู่" }, { "{0} min ago", "{0} นาทีที่แล้ว" }, { "today at {0}", "วันนี้ {0}" },
            { "yesterday", "เมื่อวาน" }, { "{0} days ago", "{0} วันที่แล้ว" },

            // game actions
            { "More options", "ตัวเลือกเพิ่มเติม" }, { "Remove from favorites", "นำออกจากรายการโปรด" }, { "Add to favorites", "เพิ่มในรายการโปรด" },
            { "Rename", "เปลี่ยนชื่อ" }, { "Rename game", "เปลี่ยนชื่อเกม" }, { "Cancel", "ยกเลิก" }, { "OK", "ตกลง" },
            { "Find cover online", "ค้นหาปกออนไลน์" }, { "Choose cover image", "เลือกภาพปก" }, { "Remove cover", "ลบภาพปก" },
            { "Change system", "เปลี่ยนเครื่องเกม" }, { "Show file in folder", "เปิดตำแหน่งไฟล์" }, { "Remove from collection", "นำออกจากคลังเกม" },
            { "File not found: {0}", "ไม่พบไฟล์: {0}" },
            { "{0} was removed from the collection. The file is still on your PC.", "นำ {0} ออกจากคลังเกมแล้ว ไฟล์ยังอยู่ในเครื่องของคุณ" },
            { "Images", "รูปภาพ" }, { "This image could not be used: {0}", "ใช้ภาพนี้ไม่ได้: {0}" },
            { "File not found: {0}. If you moved it, add its new folder.", "ไม่พบไฟล์: {0} ถ้าย้ายไฟล์ไปแล้ว ให้เพิ่มโฟลเดอร์ใหม่" },
            { "{0} is not installed", "ยังไม่ได้ติดตั้ง {0}" },
            { "{0} games run on {1}. Install it or choose its program file in Settings.", "เกม {0} ต้องเล่นด้วย {1} ติดตั้งหรือเลือกไฟล์โปรแกรมได้ในการตั้งค่า" },
            { "Open Settings", "เปิดการตั้งค่า" },
            { "{0} closed very quickly. If the game did not start, open {0} from Settings to see what is missing.", "{0} ปิดตัวเร็วผิดปกติ ถ้าเกมไม่เปิด ให้เปิด {0} จากการตั้งค่าเพื่อดูว่าขาดอะไร" },
            { "{0} closed very quickly. If the game did not start, check that the BIOS is set up, then open {0} from Settings to see what is missing.", "{0} ปิดตัวเร็วผิดปกติ ถ้าเกมไม่เปิด ให้ตรวจว่าตั้งค่า BIOS แล้ว จากนั้นเปิด {0} จากการตั้งค่าเพื่อดูว่าขาดอะไร" },
            { " (code {0})", " (รหัส {0})" },
            { "{0} could not be opened: {1}", "เปิด {0} ไม่ได้: {1}" },

            // library
            { "The library could not be saved: {0}", "บันทึกคลังเกมไม่ได้: {0}" },
            { "Library reset", "เริ่มคลังเกมใหม่" },
            { "The game library could not be read, so a new one was started. The old file is kept at:\n{0}\n\n{1}", "อ่านคลังเกมเดิมไม่ได้ จึงเริ่มคลังใหม่ ไฟล์เดิมเก็บไว้ที่:\n{0}\n\n{1}" },
            { "Choose the folder that holds your games", "เลือกโฟลเดอร์ที่เก็บเกมของคุณ" },
            { "Choose game files", "เลือกไฟล์เกม" }, { "Game files", "ไฟล์เกม" }, { "All files", "ไฟล์ทั้งหมด" },
            { "A scan is still running. Try again when it finishes.", "กำลังสแกนอยู่ รอให้เสร็จแล้วลองอีกครั้ง" },
            { "Looking for games...", "กำลังค้นหาเกม..." },
            { "{0} added.", "เพิ่มแล้ว {0}" }, { "No new games found.", "ไม่พบเกมใหม่" },
            { " Skipped {0} with no recognizable system. Put them in a folder named PS1, PS2 or PSP and scan again.", " ข้าม {0} เพราะระบุเครื่องไม่ได้ ให้ย้ายไปไว้ในโฟลเดอร์ชื่อ PS1, PS2 หรือ PSP แล้วสแกนอีกครั้ง" },
            { " {0} went to {1}, the system they are made for.", " ในจำนวนนี้ {0} อยู่ในหน้า {1} เพราะเป็นเกมของเครื่องนั้น" },
            { " Could not read {0}: {1}", " อ่านไม่ได้ {0}: {1}" },
            { "The scan failed: {0}", "สแกนไม่สำเร็จ: {0}" },
            { "unzip this 3DS game first", "แตกไฟล์ zip ของเกม 3DS ก่อนเพิ่ม" },
            { "Not found: {0}", "ไม่พบ: {0}" }, { "No permission to open {0}", "ไม่มีสิทธิ์เปิด {0}" },

            // covers
            { "Covers are already being downloaded.", "กำลังดาวน์โหลดภาพปกอยู่" },
            { "Every game already has a cover.", "ทุกเกมมีภาพปกแล้ว" },
            { "Add some games first, then covers can be found for them.", "เพิ่มเกมก่อน แล้วระบบจะค้นหาภาพปกให้" },
            { "Looking for {0}...", "กำลังค้นหา {0}..." },
            { "Cover found for {0}.", "พบภาพปกของ {0} แล้ว" },
            { "No cover matches \"{0}\". Rename the game to its full official title, or choose an image yourself.", "ไม่พบภาพปกที่ตรงกับ \"{0}\" ลองเปลี่ยนเป็นชื่อเต็มภาษาอังกฤษ หรือเลือกภาพเอง" },
            { "The cover could not be downloaded: {0}", "ดาวน์โหลดภาพปกไม่ได้: {0}" },
            { " No match for {0}.", " ไม่พบปกของ {0}" }, { " {0} failed: {1}", " ไม่สำเร็จ {0}: {1}" },
            { "Covers could not be downloaded: {0}", "ดาวน์โหลดภาพปกไม่ได้: {0}" },
            { "No connection to the cover collection.", "เชื่อมต่อคลังภาพปกไม่ได้" },
            { "The cover list was empty.", "รายชื่อภาพปกว่างเปล่า" }, { "The cover image is too large.", "ไฟล์ภาพปกใหญ่เกินไป" },
            { "The server did not return an image.", "เซิร์ฟเวอร์ไม่ได้ส่งรูปภาพกลับมา" },

            // systems
            { "Add system", "เพิ่มเครื่องเกม" }, { "Default order", "ลำดับเริ่มต้น" }, { "Removed systems", "เครื่องที่นำออก" },
            { "Change the order", "จัดเรียง" }, { "Hold and drag to change the order", "คลิกค้างแล้วลากเพื่อจัดเรียง" },
            { "Move it with up and down, then press again to put it down.", "กดขึ้นหรือลงเพื่อย้าย แล้วกดอีกครั้งเพื่อวาง" },
            { "Hold a system and drag it to change the order of the list on the left and the Collection. Removing a system hides its games; nothing is deleted from your PC.", "คลิกค้างที่เครื่องแล้วลากเพื่อจัดเรียงแถบด้านซ้ายและคลังเกม การนำเครื่องออกจะซ่อนเกมของเครื่องนั้น ไม่มีการลบไฟล์ในเครื่องของคุณ" },
            { "Every system is removed. Add one back below, or add your own.", "นำออกครบทุกเครื่องแล้ว เพิ่มกลับได้ด้านล่าง หรือเพิ่มเครื่องของคุณเอง" },
            { "Edit", "แก้ไข" }, { "Add back", "เพิ่มกลับ" }, { "Delete", "ลบถาวร" }, { "Add", "เพิ่ม" }, { "Save", "บันทึก" }, { "Choose", "เลือก" },
            { "No emulator chosen", "ยังไม่ได้เลือกอีมูเลเตอร์" },
            { "{0} was removed. Its games and play time are kept, and you can add it back below.", "นำ {0} ออกแล้ว เกมและเวลาเล่นยังเก็บไว้ เพิ่มกลับได้ด้านล่าง" },
            { "{0} is back.", "เพิ่ม {0} กลับแล้ว" }, { "Close the game first.", "ปิดเกมก่อน" },
            { "Delete {0} for good?", "ลบ {0} ถาวรไหม?" },
            { "Its settings and {0}, with their play time, are deleted from Playlist. This cannot be undone. The game files stay on your PC.", "การตั้งค่าของเครื่องนี้และ {0} พร้อมเวลาเล่นจะถูกลบออกจากเพลย์ลิสต์ และย้อนกลับไม่ได้ ไฟล์เกมยังอยู่ในเครื่องของคุณ" },
            { "Add a system", "เพิ่มเครื่องเกม" }, { "Edit system", "แก้ไขเครื่องเกม" }, { "Name", "ชื่อ" }, { "File types", "ชนิดไฟล์" }, { "For example: .sfc .smc", "เช่น .sfc .smc" },
            { "Emulator program", "โปรแกรมอีมูเลเตอร์" }, { "Game folder (optional)", "โฟลเดอร์เกม (ไม่บังคับ)" },
            { "Every file of these types in this folder belongs to this system. Useful for .iso, .chd and .zip, which several systems share.", "ไฟล์ชนิดข้างต้นทุกไฟล์ในโฟลเดอร์นี้จะเป็นของเครื่องนี้ เหมาะกับ .iso, .chd และ .zip ที่หลายเครื่องใช้ร่วมกัน" },
            { "{rom} is the game file. Add the emulator's own options around it if it needs any.", "{rom} คือไฟล์เกม ถ้าอีมูเลเตอร์ต้องใช้คำสั่งเพิ่ม ให้ใส่ไว้รอบๆ" },
            { "Enter a name.", "ใส่ชื่อเครื่อง" }, { "There is already a system with this name. It may be under Removed systems.", "มีเครื่องชื่อนี้อยู่แล้ว อาจอยู่ในรายการเครื่องที่นำออก" },
            { "Enter at least one file type, for example .sfc", "ใส่ชนิดไฟล์อย่างน้อยหนึ่งชนิด เช่น .sfc" },
            { "This program was not found.", "ไม่พบโปรแกรมนี้" }, { "This folder was not found.", "ไม่พบโฟลเดอร์นี้" },
            { "Choose an emulator for {0}", "เลือกอีมูเลเตอร์ให้ {0}" }, { "Its emulator program has not been chosen, or is no longer there.", "ยังไม่ได้เลือกโปรแกรมอีมูเลเตอร์ หรือไฟล์โปรแกรมไม่อยู่แล้ว" },

            // settings
            { "General", "ทั่วไป" }, { "Controls", "การควบคุม" }, { "Games and emulators", "เกมและอีมูเลเตอร์" },
            { "Sound", "เสียง" }, { "Interface sounds (SFX)", "เสียงตอบสนองของปุ่ม (SFX)" }, { "Effects volume", "ระดับเสียง SFX" },
            { "Background music (BGM)", "เพลงประกอบ (BGM)" }, { "Music volume", "ระดับเสียง BGM" },
            { "The music fades out when a game starts and comes back when it closes. It also pauses while you use another window.", "เพลงจะค่อยๆ เงียบเมื่อเปิดเกม และกลับมาเมื่อเกมปิด รวมถึงหยุดชั่วคราวเมื่อคุณสลับไปหน้าต่างอื่น" },
            { "Reset all", "คืนค่าทั้งหมด" }, { "Reset", "คืนค่า" }, { "Reset to default", "คืนค่าเริ่มต้น" },
            { "Reset all controls?", "คืนค่าการควบคุมทั้งหมดไหม?" },
            { "Every keyboard, mouse and controller setting on this page goes back to its default.", "ปุ่มคีย์บอร์ด เมาส์ และจอยทั้งหมดในหน้านี้จะกลับเป็นค่าเริ่มต้น" },
            { "All controls are back to their defaults.", "คืนค่าการควบคุมทั้งหมดแล้ว" },
            { "These control Playlist. Buttons inside a game are set in its emulator. In the list on the left, up and down choose a section and right opens its page; left comes back. Select a box, then press the new button. Esc always goes back.", "ปุ่มเหล่านี้ใช้ควบคุมเพลย์ลิสต์ ส่วนปุ่มในเกมตั้งที่อีมูเลเตอร์ของเกมนั้น ในแถบซ้าย กดขึ้น/ลงเพื่อเลือกหมวด กดขวาเพื่อเข้าหน้านั้น กดซ้ายเพื่อกลับมา กดช่องที่ต้องการแล้วกดปุ่มใหม่ ปุ่ม Esc ใช้ย้อนกลับเสมอ" },
            { "No controller detected yet. Connect one and press any button.", "ยังไม่พบจอย เชื่อมต่อจอยแล้วกดปุ่มใดก็ได้" }, { "Controller: {0}", "จอย: {0}" },
            { "Action", "คำสั่ง" }, { "Keyboard", "คีย์บอร์ด" }, { "Mouse", "เมาส์" }, { "Controller", "จอย" }, { "Not set", "ยังไม่ตั้ง" },
            { "Press a key...", "กดปุ่ม..." }, { "Press a mouse button...", "กดปุ่มเมาส์..." }, { "Press a button...", "กดปุ่มจอย..." },
            { "Move up", "เลื่อนขึ้น" }, { "Move down", "เลื่อนลง" }, { "Move left", "เลื่อนซ้าย" }, { "Move right", "เลื่อนขวา" },
            { "Select or play", "เลือกหรือเล่น" }, { "Go back", "ย้อนกลับ" }, { "Add or remove favorite", "เพิ่มหรือนำออกจากรายการโปรด" }, { "Game options", "ตัวเลือกของเกม" },
            { "Previous tab at the top", "แถบเมนูด้านบน ก่อนหน้า" }, { "Next tab at the top", "แถบเมนูด้านบน ถัดไป" }, { "Tabs", "แถบเมนู" },
            { "Previous section", "หมวดก่อนหน้า" }, { "Next section", "หมวดถัดไป" }, { "Search", "ค้นหา" },
            { "Move", "เลื่อน" }, { "Select", "เลือก" }, { "Back", "กลับ" }, { "Enter page", "เข้าหน้านี้" }, { "Put it down", "วาง" }, { "Favorite", "รายการโปรด" }, { "Options", "ตัวเลือก" },
            { "Previous", "ก่อนหน้า" }, { "Scroll", "เลื่อนหน้า" }, { "Links", "ลิงก์" }, { "Address bar", "ช่องที่อยู่เว็บ" },
            { "When you press the PS or Guide button, Steam comes up over Playlist. We recommend switching off \"Guide button focuses Steam\".", "เมื่อกดปุ่ม PS หรือปุ่มไกด์ Steam จะเด้งขึ้นมาทับ Playlist แนะนำให้ปิด \"ปุ่มไกด์โฟกัสไปยัง Steam\"" },
            { "Recommended: switch off Steam's guide button", "แนะนำให้ปิดปุ่มไกด์ของ Steam" },
            { "In Steam: Settings > Controller > Show advanced settings.", "ใน Steam: การตั้งค่า > คอนโทรลเลอร์ > แสดงการตั้งค่าขั้นสูง" }, { "Switch it off in Steam", "ไปปิดใน Steam" }, { "Later", "ไว้ทีหลัง" },
            { "Done. The PS or Guide button no longer opens Steam.", "เรียบร้อย ปุ่ม PS หรือปุ่มไกด์จะไม่เรียก Steam ขึ้นมาแล้ว" },
            { "Go to the home page", "ไปหน้าแรก" }, { "Use the controller touchpad as a mouse", "ใช้แทร็กแพดบนจอยเป็นเมาส์" }, { "On the covers: swipe left or right to flip through them", "หน้าอัลบัม: ปัดซ้ายหรือขวาเพื่อเลื่อนปก" }, { "Move the pointer, press to click, two fingers scroll", "เลื่อนเมาส์ กดเพื่อคลิก ลากสองนิ้วเพื่อเลื่อนหน้า" },
            { "For DualSense and DualShock 4, while this window is in front. In Nintendo DS games opened from here it is the stylus: move to point, press and hold to touch. If the pointer moves twice as far, Steam is moving it as well: switch one of them off. Over Bluetooth some controllers do not send the touchpad.", "ใช้ได้กับ DualSense และ DualShock 4 เมื่อหน้าต่างนี้อยู่ด้านหน้า ในเกม Nintendo DS ที่เปิดจากที่นี่จะใช้แทนปากกา: ลากเพื่อเลื่อน กดค้างเพื่อแตะ ถ้าเมาส์ขยับซ้อนกัน แปลว่า Steam กำลังขยับเมาส์ด้วย ให้ปิดที่ใดที่หนึ่ง เมื่อต่อผ่าน Bluetooth จอยบางตัวอาจไม่ส่งข้อมูลแทร็กแพด" },
            { "Light vibration when moving and selecting", "สั่นเบาๆ เมื่อเลื่อนและกดยืนยัน" },
            { "For Xbox and other XInput controllers, DualSense and DualShock 4. Only the controller you are using vibrates, and never during a game.", "ใช้ได้กับจอย Xbox และจอย XInput อื่นๆ, DualSense และ DualShock 4 จะสั่นเฉพาะจอยที่กำลังใช้ และไม่สั่นระหว่างเล่นเกม" },
            { "Vibration strength", "ความแรงการสั่น" }, { "Very soft", "เบามาก" }, { "Soft", "เบา" }, { "Normal", "ปกติ" },
            { "Button hints","แถบบอกปุ่ม" }, { "Button guide", "คู่มือปุ่ม" }, { "Controller icons", "ไอคอนจอย" }, { "Automatic", "อัตโนมัติ" }, { "Always the same", "ปุ่มที่เปลี่ยนไม่ได้" },
            { "Go back or clear the search", "ย้อนกลับหรือล้างช่องค้นหา" }, { "Go to the next control", "ไปยังปุ่มถัดไป" },
            { "Move and select in menus and dialogs", "เลื่อนและเลือกในเมนูและกล่องข้อความ" }, { "Address bar of an open web page", "ช่องที่อยู่ของหน้าเว็บที่เปิดอยู่" },
            { "Select; twice on a cover plays the game", "เลือก กดสองครั้งที่ปกเพื่อเล่นเกม" }, { "Game options, on a cover", "ตัวเลือกของเกม เมื่อกดที่ปก" },
            { "Scroll the games or change the section", "เลื่อนดูเกมหรือเปลี่ยนหมวด" }, { "Hold and drag to change the order of the systems", "กดค้างแล้วลากเพื่อเรียงลำดับระบบ" },
            { "Move, like the direction buttons", "เลื่อน เหมือนปุ่มทิศทาง" }, { "On a web page: up and down scroll, left and right go from link to link", "ในหน้าเว็บ: ขึ้นลงเพื่อเลื่อนหน้า ซ้ายขวาเพื่อไปทีละลิงก์" },
            { "On-screen keyboard", "คีย์บอร์ดบนจอ" }, { "Type", "พิมพ์" }, { "Erase", "ลบ" }, { "Space", "เว้นวรรค" },
            { "On-screen keyboard: erase", "คีย์บอร์ดบนจอ: ลบ" }, { "On-screen keyboard: space", "คีย์บอร์ดบนจอ: เว้นวรรค" },
            { "On-screen keyboard: change the language", "คีย์บอร์ดบนจอ: สลับภาษา" }, { "On-screen keyboard: go to the results", "คีย์บอร์ดบนจอ: ตกลงและไปที่ผลการค้นหา" },
            { "Wheel click", "คลิกล้อเมาส์" }, { "Side button 1", "ปุ่มข้าง 1" }, { "Side button 2", "ปุ่มข้าง 2" },
            { "Press the new key, with Ctrl, Alt or Shift if you like. Esc cancels, Delete clears.", "กดปุ่มใหม่ ใช้ร่วมกับ Ctrl, Alt หรือ Shift ได้ กด Esc เพื่อยกเลิก Delete เพื่อล้าง" },
            { "Press the wheel or a side button. Esc cancels, Delete clears.", "กดล้อเมาส์หรือปุ่มข้าง กด Esc เพื่อยกเลิก Delete เพื่อล้าง" },
            { "Press a button on the controller. Esc cancels, Delete clears.", "กดปุ่มบนจอย กด Esc เพื่อยกเลิก Delete เพื่อล้าง" },
            { "Left and right click are reserved. Press the wheel or a side button.", "คลิกซ้ายและขวาใช้ไม่ได้ ให้กดล้อเมาส์หรือปุ่มข้าง" },
            { "That key is reserved. Press another one.", "ปุ่มนี้ใช้ไม่ได้ กดปุ่มอื่น" },
            { "{0} is already used for \"{1}\". Press it again to move it here, or press something else.", "{0} ใช้กับ \"{1}\" อยู่แล้ว กดซ้ำเพื่อย้ายมาที่นี่ หรือกดปุ่มอื่น" },
            { "Saved: {0}", "บันทึกแล้ว: {0}" }, { "Cleared.", "ล้างแล้ว" }, { "Moving always needs a button, so this is back to its default.", "การเลื่อนต้องมีปุ่มเสมอ จึงคืนเป็นค่าเริ่มต้นแล้ว" }, { "Back to default.", "คืนค่าเริ่มต้นแล้ว" },
            { "Not set any more: {0} now belongs to \"{1}\".", "ช่องนี้ว่างแล้ว เพราะ {0} ย้ายไปใช้กับ \"{1}\"" },
            { "Install missing", "ติดตั้งตัวที่ขาด" }, { "Detect again", "ค้นหาอีกครั้ง" }, { "Start games in fullscreen", "เปิดเกมแบบเต็มจอ" },
            { "Install", "ติดตั้ง" }, { "Open", "เปิด" }, { "Browse", "เลือกไฟล์" }, { "Launch command", "คำสั่งเปิดเกม" },
            { "[rom] is the game file, [fs] is the fullscreen option. Clear the box to restore the default.", "[rom] คือไฟล์เกม [fs] คือตัวเลือกเต็มจอ ลบข้อความทั้งหมดเพื่อกลับไปใช้ค่าเริ่มต้น" },
            { "Plays decrypted .3ds, .cci, .cxi and .3dsx files. A .cia file has to be installed inside Azahar. Some games also need system files from your own 3DS.", "เล่นไฟล์ .3ds, .cci, .cxi และ .3dsx ที่ถอดรหัสแล้ว ส่วนไฟล์ .cia ต้องติดตั้งในโปรแกรม Azahar ก่อน บางเกมต้องใช้ไฟล์ระบบจากเครื่อง 3DS ของคุณเองด้วย" },
            { "No BIOS or extra files needed.", "ไม่ต้องใช้ BIOS หรือไฟล์เพิ่ม" }, { "BIOS guide", "คู่มือ BIOS" }, { "Open BIOS folder", "เปิดโฟลเดอร์ BIOS" },
            { "System files guide", "คู่มือไฟล์ระบบ" }, { "Visual C++ runtime", "Visual C++ runtime" }, { "Artic Setup Tool", "Artic Setup Tool" },
            { "Runs DS games without BIOS files. Only the DS start screen and DSi mode need files from your own console.", "เล่นเกม DS ได้โดยไม่ต้องใช้ BIOS ใช้ไฟล์จากเครื่องของคุณเองเฉพาะหน้าจอเริ่มต้นของ DS และโหมด DSi" },
            { "Show installed Steam games", "แสดงเกม Steam ที่ติดตั้งไว้" },
            { "Titles, covers and play time are read from Steam on this PC. Games open through Steam. Switching this off and on brings back games you removed from the collection.", "ชื่อเกม ภาพปก และเวลาเล่นอ่านจาก Steam ในเครื่องนี้ เกมจะเปิดผ่าน Steam ถ้าปิดแล้วเปิดใหม่ เกม Steam ที่เคยนำออกจากคลังจะกลับมา" },
            { "Use the Steam cover", "ใช้ภาพปกจาก Steam" },
            { "Steam account", "บัญชี Steam" }, { "Steam Web API key", "Steam Web API key" }, { "Get a key", "ขอ key" }, { "Connect", "เชื่อมต่อ" }, { "Disconnect", "ยกเลิกการเชื่อมต่อ" },
            { "Connect with your own Steam Web API key to see every game you own, install them, and see your achievements. The key is encrypted on this PC and sent to Steam only. Never share it.", "ใส่ Steam Web API key ของคุณเอง เพื่อดูเกมทั้งหมดในบัญชี ติดตั้งเกม และดู achievement ระบบจะเข้ารหัส key เก็บไว้ในเครื่องนี้และส่งไปที่ Steam เท่านั้น อย่าบอก key กับใคร" },
            { "Show games that are not installed", "แสดงเกมที่ยังไม่ได้ติดตั้ง" }, { "Asking Steam...", "กำลังถาม Steam..." }, { "Connected. {0} in your account.", "เชื่อมต่อแล้ว ในบัญชีมี {0}" }, { "Steam account: {0}", "บัญชี Steam: {0}" },
            { "A key has 32 letters and numbers. Copy it from the Steam page.", "key มีตัวอักษรและตัวเลขรวม 32 ตัว คัดลอกได้จากหน้าเว็บ Steam" },
            { "Disconnect the Steam account?", "ยกเลิกการเชื่อมต่อบัญชี Steam?" }, { "The key could not be deleted: {0}", "ลบ key ไม่ได้: {0}" },
            { "The key is deleted from this PC. Installed Steam games stay in the collection. To make the key useless everywhere, revoke it on the Steam page too.", "key จะถูกลบจากเครื่องนี้ เกม Steam ที่ติดตั้งไว้ยังอยู่ในคลัง ถ้าต้องการให้ key ใช้ไม่ได้อีกเลย ให้ยกเลิก key ในหน้าเว็บ Steam ด้วย" },
            { "The saved key belongs to another Windows user. Disconnect, then enter it again.", "key ที่บันทึกไว้เป็นของผู้ใช้ Windows คนอื่น ให้ยกเลิกการเชื่อมต่อแล้วใส่ใหม่" },
            { "No Steam account was found on this PC. Sign in to Steam first.", "ไม่พบบัญชี Steam ในเครื่องนี้ ให้เข้าสู่ระบบใน Steam ก่อน" },
            { "Steam did not accept this key. Check it, or get a new one.", "Steam ไม่ยอมรับ key นี้ ตรวจดูอีกครั้งหรือขอ key ใหม่" }, { "Steam has had too many questions for now. Try again later.", "ถาม Steam บ่อยเกินไป ลองใหม่ภายหลัง" },
            { "Steam shows no games for this account. Use a key made with the same account, or set Game details to Public in your Steam privacy settings.", "Steam ไม่แสดงเกมของบัญชีนี้ ให้ใช้ key ที่สร้างจากบัญชีเดียวกัน หรือตั้งรายละเอียดเกมเป็นสาธารณะในการตั้งค่าความเป็นส่วนตัวของ Steam" },
            { "Not installed", "ยังไม่ได้ติดตั้ง" }, { "Installed", "ติดตั้งแล้ว" }, { "Nothing installed here yet", "ยังไม่มีเกมที่ติดตั้ง" }, { "Choose a game under All games and press Install.", "เลือกเกมในหน้าเกมทั้งหมดแล้วกดติดตั้ง" },
            { "Continue in Steam to install {0}. It can be played here once Steam is done.", "ทำต่อในหน้าต่าง Steam เพื่อติดตั้ง {0} เสร็จแล้วจะเล่นจากที่นี่ได้เลย" }, { "{0} is installed and ready to play.", "ติดตั้ง {0} เสร็จแล้ว พร้อมเล่น" },
            { "Installed and ready to play", "ติดตั้งเสร็จแล้ว พร้อมเล่น" }, { "{0} more waiting", "รออีก {0} เกม" },
            { "Uninstall", "ถอนการติดตั้ง" }, { "Uninstall {0}?", "ถอนการติดตั้ง {0} ไหม?" }, { "Uninstalled", "ถอนการติดตั้งแล้ว" }, { "Uninstalling", "กำลังถอนการติดตั้ง" }, { "Uninstalling {0}%", "กำลังถอนการติดตั้ง {0}%" },
            { "This frees {0}. Only the files that Steam installed are deleted.", "จะได้พื้นที่คืน {0} ลบเฉพาะไฟล์ที่ Steam ติดตั้งไว้" },
            { "{0} other files, such as saves or mods, stay in {1}", "ไฟล์อื่นอีก {0} ไฟล์ เช่น เซฟหรือม็อด จะยังอยู่ใน {1}" },
            { "Steam closes for this and opens again afterwards, without its window.", "Steam จะปิดระหว่างลบ แล้วเปิดใหม่โดยไม่แสดงหน้าต่าง" },
            { "{0} is being removed in the background.", "กำลังถอนการติดตั้ง {0} อยู่เบื้องหลัง" }, { "{0} is still being removed. Try again in a moment.", "ยังถอนการติดตั้ง {0} อยู่ รอสักครู่แล้วลองใหม่" },
            { "{0} was uninstalled. {1} is free again.", "ถอนการติดตั้ง {0} แล้ว ได้พื้นที่คืน {1}" }, { "The game could not be removed: {0}", "ถอนการติดตั้งไม่ได้: {0}" },
            { "Some files of {0} could not be deleted, maybe because they are in use. Close the game, then uninstall it again.", "ลบไฟล์บางไฟล์ของ {0} ไม่ได้ อาจเพราะกำลังถูกใช้อยู่ ให้ปิดเกมแล้วถอนการติดตั้งอีกครั้ง" },
            { "Steam has just changed something about this game, so nothing was deleted. Try again.", "Steam เพิ่งเปลี่ยนข้อมูลของเกมนี้ จึงยังไม่ได้ลบอะไร ลองใหม่อีกครั้ง" },
            { "Steam has to close to remove a game, but a game is running or being downloaded. Try again later.", "ต้องปิด Steam ก่อนจึงจะถอนเกมได้ แต่ตอนนี้มีเกมเปิดหรือกำลังดาวน์โหลดอยู่ ลองใหม่ภายหลัง" },
            { "Uninstall {0} in Steam's window?", "ถอนการติดตั้ง {0} ในหน้าต่าง Steam ไหม?" }, { "It is not certain which files belong to this game, so only Steam itself should remove it.", "ยังไม่แน่ใจว่าไฟล์ไหนเป็นของเกมนี้ จึงควรให้ Steam ลบเอง" },
            { "If Playlist also opens with Windows, it opens right after you sign in, without waiting for the other programs.", "ถ้าเปิด Playlist พร้อม Windows ด้วย จะเปิดทันทีหลังลงชื่อเข้าใช้ โดยไม่รอโปรแกรมอื่น" },
            { "Install status", "สถานะการติดตั้ง" }, { "Preparing", "กำลังเตรียม" }, { "Waiting in Steam", "รอคิวใน Steam" }, { "Installing", "กำลังติดตั้ง" }, { "Installing {0}%", "กำลังติดตั้ง {0}%" },
            { "Almost done", "ใกล้เสร็จแล้ว" }, { "Install paused", "หยุดติดตั้งชั่วคราว" }, { "Install failed", "ติดตั้งไม่สำเร็จ" },
            { "Steam has not stored enough about this game on this PC to install it from here.", "Steam ในเครื่องนี้ยังไม่มีข้อมูลของเกมนี้พอที่จะติดตั้งจากที่นี่" },
            { "This game has a licence agreement that you have to read and accept yourself. Only Steam's own window can show it.", "เกมนี้มีข้อตกลงการใช้งานที่คุณต้องอ่านและยอมรับเอง ซึ่งแสดงได้ในหน้าต่างของ Steam เท่านั้น" },
            { "Steam is getting ready to install {0} in the background.", "Steam กำลังเตรียมติดตั้ง {0} อยู่เบื้องหลัง" }, { "Steam is installing {0} in the background. You can go on playing.", "Steam กำลังติดตั้ง {0} อยู่เบื้องหลัง เล่นเกมอื่นต่อได้เลย" },
            { "Steam is still getting ready to install {0}. Try again in a moment.", "Steam กำลังเตรียมติดตั้ง {0} อยู่ รอสักครู่แล้วลองใหม่" },
            { "Nobody is signed in to Steam. Sign in there first.", "ยังไม่ได้เข้าสู่ระบบใน Steam ให้เข้าสู่ระบบก่อน" }, { "Steam did not take the game.", "Steam ไม่รับเกมนี้" },
            { "Steam has to open again before it takes a new game, but a game is running or being downloaded. Try again later.", "ต้องเปิด Steam ใหม่ก่อนจึงจะรับเกมเพิ่มได้ แต่ตอนนี้มีเกมเปิดหรือกำลังดาวน์โหลดอยู่ ลองใหม่ภายหลัง" },
            { "Install {0} in Steam's window?", "ติดตั้ง {0} ในหน้าต่าง Steam ไหม?" }, { "Open Steam", "เปิด Steam" }, { "Open Steam's downloads", "เปิดหน้าดาวน์โหลดของ Steam" },
            { "Pausing, going on and cancelling are done in Steam's list of downloads.", "ถ้าต้องการหยุดชั่วคราว ทำต่อ หรือยกเลิก ให้ทำในหน้าดาวน์โหลดของ Steam" },
            { "Where should {0} go?", "ติดตั้ง {0} ไว้ที่ไหน?" }, { "Needs about {0}.", "ใช้พื้นที่ประมาณ {0}" }, { "{0} free", "ว่าง {0}" }, { "may be too small", "อาจไม่พอ" },
            { "Steam installs it in the background and may open again for that, without its window.", "Steam จะติดตั้งอยู่เบื้องหลัง และอาจเปิดตัวเองใหม่โดยไม่แสดงหน้าต่าง" },
            { "For another place, add it in Steam under Settings, Storage. It is then listed here.", "ถ้าต้องการที่อื่น ให้เพิ่มใน Steam ที่การตั้งค่า > พื้นที่จัดเก็บ แล้วจะแสดงในรายการนี้" },
            { "Found {0} that are not installed. Look under All games.", "พบ {0} ที่ยังไม่ได้ติดตั้ง ดูได้ในแถบเกมทั้งหมด" },
            { "{0} was removed from the collection. It is still in your Steam account.", "นำ {0} ออกจากคลังเกมแล้ว เกมยังอยู่ในบัญชี Steam ของคุณ" },
            { "Achievements", "Achievement" }, { "Achievements {0}", "Achievement {0}" }, { "achievements", "achievement" }, { "{0} of {1} achievements", "ได้แล้ว {0} จาก {1} achievement" },
            { "The achievements could not be read: {0}", "อ่าน achievement ไม่ได้: {0}" }, { "Steam shows no achievements for {0}.", "Steam ไม่แสดง achievement ของ {0}" },
            { "Hidden until you get it", "ซ่อนไว้จนกว่าจะได้" }, { "Not yet", "ยังไม่ได้" }, { "Done", "ได้แล้ว" },
            { "Add Steam folder", "เพิ่มโฟลเดอร์ Steam" }, { "Found automatically", "พบอัตโนมัติ" },
            { "Choose a Steam library folder, for example D:\\SteamLibrary", "เลือกโฟลเดอร์คลัง Steam เช่น D:\\SteamLibrary" },
            { "That is not a Steam library. Choose the folder that contains \"steamapps\".", "โฟลเดอร์นี้ไม่ใช่คลัง Steam ให้เลือกโฟลเดอร์ที่มี \"steamapps\" อยู่ข้างใน" },
            { "Steam itself was not found on this PC. Its games need Steam to open.", "ไม่พบโปรแกรม Steam ในเครื่องนี้ เกม Steam ต้องเปิดผ่าน Steam" },
            { "{0} is already in use. No new games found.", "ใช้โฟลเดอร์ {0} อยู่แล้ว ไม่พบเกมใหม่" },
            { "{0} was added. No new games found.", "เพิ่ม {0} แล้ว ไม่พบเกมใหม่" },
            { "Install a game in Steam, or add the Steam folder that holds your games.", "ติดตั้งเกมใน Steam หรือเพิ่มโฟลเดอร์ Steam ที่เก็บเกมของคุณ" },
            { "{0} was removed from the collection. It is still installed in Steam.", "นำ {0} ออกจากคลังเกมแล้ว เกมยังติดตั้งอยู่ใน Steam" },
            { "Opening the game...", "กำลังเปิดเกม..." }, { "Opening through Steam...", "กำลังเปิดผ่าน Steam..." },
            { "Waiting for the game's own launcher...", "กำลังรอ launcher ของเกม..." }, { "Show the launcher", "แสดง launcher" },
            { "The game's own launcher is open. If it needs a sign-in or a click, show it.", "launcher ของเกมเปิดอยู่ ถ้าต้องล็อกอินหรือกดอะไรในนั้น ให้แสดงขึ้นมา" },
            { "This is taking longer than usual. You can go back; what is opening stays open.", "ใช้เวลานานกว่าปกติ กดกลับได้เลย โปรแกรมที่กำลังเปิดจะไม่ถูกปิด" },
            { "{0} is still opening in its own window. Close it there if you want to play something else.", "{0} ยังเปิดอยู่ในหน้าต่างของตัวเอง ถ้าจะเล่นเกมอื่นให้ปิดที่หน้าต่างนั้นก่อน" },
            { "Starting {0} through Steam...","กำลังเปิด {0} ผ่าน Steam..." },
            { "{0} has not started yet. Steam may be updating it or waiting for an answer in its own window.", "{0} ยังไม่เปิด Steam อาจกำลังอัปเดตเกมหรือรอคำตอบอยู่ในหน้าต่างของ Steam" },
            { "The Steam games could not be read: {0}", "อ่านเกม Steam ไม่ได้: {0}" },
            { "Not found on this PC", "ไม่พบในเครื่องนี้" },
            { "No BIOS needed. RMG also works: choose RMG.exe with Browse. Project64 keeps its own fullscreen setting.", "ไม่ต้องใช้ BIOS ใช้ RMG แทนได้ โดยกดเลือกไฟล์แล้วเลือก RMG.exe ส่วน Project64 ตั้งเต็มจอในโปรแกรมเอง" },
            { "Needs a PS1 BIOS from your own console, placed in {0}", "ต้องมี BIOS PS1 จากเครื่องของคุณเอง วางไว้ที่ {0}" },
            { "Needs a PS2 BIOS from your own console, placed in {0}", "ต้องมี BIOS PS2 จากเครื่องของคุณเอง วางไว้ที่ {0}" },
            { "Choose the program file for {0}", "เลือกไฟล์โปรแกรมของ {0}" }, { "Programs", "โปรแกรม" },
            { "Install with winget?", "ติดตั้งด้วย winget ไหม?" },
            { "Windows will download and install:\n{0}\n\nA command window opens. If it asks about license terms, read and answer there.", "Windows จะดาวน์โหลดและติดตั้ง:\n{0}\n\nจะมีหน้าต่างคำสั่งเปิดขึ้น ถ้าถามเรื่องข้อตกลงการใช้งาน ให้อ่านและตอบในหน้าต่างนั้น" },
            { "The install could not start: {0}", "เริ่มติดตั้งไม่ได้: {0}" },
            { "Game folders", "โฟลเดอร์เกม" }, { "Add folder", "เพิ่มโฟลเดอร์" }, { "Scan again", "สแกนอีกครั้ง" }, { "Remove", "นำออก" },
            { "No folders yet. Folders you add are scanned for new games every time the app starts.", "ยังไม่มีโฟลเดอร์ โฟลเดอร์ที่เพิ่มจะถูกสแกนหาเกมใหม่ทุกครั้งที่เปิดแอป" },
            { "Appearance", "การแสดงผล" }, { "Liquid Glass motion", "ภาพเคลื่อนไหว Liquid Glass" },
            { "Open Playlist when Windows starts", "เปิด Playlist เมื่อเปิด Windows" }, { "The startup setting could not be changed: {0}", "เปลี่ยนการตั้งค่าเปิดพร้อม Windows ไม่ได้: {0}" },
            { "Moves the backdrop, light and controls while this window is in front. It pauses when you play or switch to another window.", "พื้นหลัง แสง และปุ่มจะเคลื่อนไหวเมื่อหน้าต่างนี้อยู่ด้านหน้า และหยุดเมื่อคุณเล่นเกมหรือสลับไปหน้าต่างอื่น" },
            { "Performance mode", "โหมดประสิทธิภาพ" },
            { "Makes the app lighter for this PC: the backdrop and glass run at 30 fps with less detail, without ripples, pointer light or bouncing buttons. Windows settings stay as they are.", "ช่วยให้แอปเบาเครื่องขึ้น โดยลดพื้นหลังและกระจกเหลือ 30 fps ลดรายละเอียด และปิดคลื่นตอนคลิก แสงตามเมาส์ และการเด้งของปุ่ม ไม่เปลี่ยนการตั้งค่าของ Windows" },
            { "Cover art", "ภาพปก" }, { "Find missing covers", "ค้นหาปกที่ขาด" }, { "Auto-Upscale Covers", "อัพสเกลรูปปกอัตโนมัติ (Auto-Upscale Covers)" }, { "Download missing and HD covers automatically", "ดาวน์โหลดปกที่ขาดและปก HD อัตโนมัติ" },
            { "Covers come from the public libretro thumbnail collection on GitHub. Titles are matched on this PC; only the matching cover is requested. Full-size artwork for Steam games comes from Steam. Enlarging happens on this PC and keeps the original cover.", "ภาพปกมาจากคลังสาธารณะ libretro บน GitHub การจับคู่ชื่อเกมทำในเครื่องนี้ และขอเฉพาะภาพปกที่ตรงกันเท่านั้น ส่วนภาพ HD ของเกม Steam มาจาก Steam โดยตรง การขยายภาพทำในเครื่องนี้และเก็บปกเดิมไว้" },

            // PC games
            { "Add a PC game", "เพิ่มเกม PC" }, { "Game details", "รายละเอียดเกม" }, { "Cover", "ภาพปก" }, { "Process name (optional)", "ชื่อ process ของเกม (ไม่บังคับ)" },
            { "Choose the game's own program", "เลือกไฟล์โปรแกรมของตัวเกม" }, { "Enter a name for the game.", "ใส่ชื่อเกม" },
            { "For a game that opens through its own launcher: the program of the game itself, for example game.exe. Play time counts while it runs. Task Manager shows the name under Details.", "สำหรับเกมที่เปิดผ่าน launcher ของตัวเอง ให้ใส่ชื่อโปรแกรมของตัวเกม เช่น game.exe ระบบจะนับเวลาเล่นระหว่างที่โปรแกรมนี้เปิดอยู่ ดูชื่อได้ใน Task Manager แท็บรายละเอียด" },
            { "That is not the name of a program. Try something like game.exe", "นี่ไม่ใช่ชื่อโปรแกรม ลองพิมพ์แบบ game.exe" },
            { "Press Add files and choose the .exe or a shortcut of a game. You can also drag it into this window.", "กดเพิ่มไฟล์แล้วเลือกไฟล์ .exe หรือ shortcut ของเกม หรือลากมาวางในหน้าต่างนี้ก็ได้" },
            { "{0} is not a shortcut to a game.", "{0} ไม่ใช่ shortcut ของเกม" }, { "{0} is already in the collection.", "มี {0} ในคลังเกมอยู่แล้ว" },
            { "{0} was not opened, because Windows did not get permission.", "ไม่ได้เปิด {0} เพราะไม่ได้อนุญาตในหน้าต่างของ Windows" },
            { "{0} was not seen running. Its launcher may still be busy, or the process name {1} is not right.", "ไม่พบว่า {0} เปิดขึ้นมา launcher อาจยังทำงานไม่เสร็จ หรือชื่อ process {1} ไม่ถูกต้อง" },
            { "{0} was not seen running. If it opens through a launcher, enter its process name in the game options.", "ไม่พบว่า {0} เปิดขึ้นมา ถ้าเกมเปิดผ่าน launcher ให้ใส่ชื่อ process ในตัวเลือกของเกม" },
            { "{0} closed before its window appeared. If it opens through a launcher, enter its process name in the game options.", "{0} ปิดตัวก่อนที่หน้าต่างเกมจะขึ้น ถ้าเกมเปิดผ่าน launcher ให้ใส่ชื่อ process ในตัวเลือกของเกม" },

            // graphics presets
            { "Graphics", "กราฟิก" }, { "My settings", "ค่าของฉัน" }, { "Smooth first", "ลื่นก่อน" }, { "Balanced", "สมดุล" }, { "Looks first", "สวยก่อน" }, { "Restore original", "คืนค่าเดิม" },
            { "Graphics presets are written into the settings of the emulator once, when you choose one. Your settings are copied first. What you set for a single game inside the emulator still comes first.", "พรีเซ็ตกราฟิกจะเขียนลงในการตั้งค่าของอีมูเลเตอร์ครั้งเดียวตอนที่เลือก โดยสำรองค่าเดิมไว้ก่อน ค่าที่ตั้งแยกรายเกมในอีมูเลเตอร์ยังมีผลเหนือกว่าพรีเซ็ต" },
            { "Its settings file was not found: {0}. Open the emulator once, then try again.", "ไม่พบไฟล์ตั้งค่า: {0} เปิดอีมูเลเตอร์หนึ่งครั้งแล้วลองใหม่" },
            { "The emulator is open. Close it first, then choose again.", "อีมูเลเตอร์เปิดอยู่ ปิดก่อนแล้วเลือกอีกครั้ง" },
            { "None of the settings were found in {0}, so nothing was changed.", "ไม่พบค่าที่ต้องแก้ใน {0} จึงไม่ได้เปลี่ยนอะไร" }, { "Not found and passed over: {0}", "ข้ามค่าที่หาไม่พบ: {0}" },
            { "Playlist leaves the settings of {0} alone from now on. The last preset is still in them; Restore original takes it out.", "จากนี้ Playlist จะไม่แตะการตั้งค่าของ {0} ค่าจากพรีเซ็ตล่าสุดยังอยู่ กดคืนค่าเดิมถ้าต้องการเอาออก" },
            { "{0} has its earlier graphics settings back.", "คืนค่ากราฟิกเดิมของ {0} แล้ว" }, { "The graphics settings of {0} were changed.", "เปลี่ยนค่ากราฟิกของ {0} แล้ว" },
            { "The settings of {0} could not be changed: {1}", "เปลี่ยนการตั้งค่าของ {0} ไม่ได้: {1}" },

            // backup
            { "backup", "ชุด" }, { "Backup", "สำรองข้อมูล" }, { "Off", "ปิด" }, { "Back up now", "สำรองตอนนี้" }, { "Restore", "กู้คืน" }, { "Back up automatically", "สำรองอัตโนมัติ" }, { "Backup folder", "โฟลเดอร์สำรอง" },
            { "Holds the library, covers you chose yourself, and the saves and save states of the emulators. Made after a game when its saves have changed, and once a day; the last 10 are kept. Not included: saves of Steam games and of systems you added, BIOS files, keys and browser data.", "เก็บคลังเกม ปกที่คุณเลือกเอง และเซฟกับ save state ของอีมูเลเตอร์ สำรองหลังเล่นเกมเมื่อเซฟเปลี่ยน และวันละครั้ง โดยเก็บ 10 ชุดล่าสุด ไม่รวมเซฟของเกม Steam และเครื่องที่คุณเพิ่มเอง ไฟล์ BIOS คีย์ และข้อมูลเบราว์เซอร์" },
            { "No backup yet.", "ยังไม่มีชุดสำรอง" }, { "Backing up...", "กำลังสำรอง..." }, { "Restoring...", "กำลังกู้คืน..." }, { "{0} KB", "{0} KB" }, { "{0} MB", "{0} MB" },
            { "Last backup: {0} · {1} kept, {2}", "สำรองล่าสุด: {0} · เก็บไว้ {1} รวม {2}" }, { "Backup made: the library and {0} of saves.", "สำรองแล้ว: คลังเกมและเซฟ {0}" },
            { "The backup was made, but {0} could not be read, for example {1}", "สำรองแล้ว แต่อ่านไม่ได้ {0} เช่น {1}" }, { "The backup could not be made: {0}", "สำรองไม่สำเร็จ: {0}" }, { "The backup folder could not be read: {0}", "อ่านโฟลเดอร์สำรองไม่ได้: {0}" },
            { "Choose the folder for the backups. Another drive is safer.", "เลือกโฟลเดอร์สำหรับเก็บชุดสำรอง แนะนำให้อยู่คนละไดรฟ์" },
            { "Restore a backup", "กู้คืนจากชุดสำรอง" }, { "Choose what to bring back, then a backup. What you have now is backed up first.", "เลือกสิ่งที่จะกู้คืน แล้วเลือกชุดสำรอง แอปจะสำรองข้อมูลปัจจุบันไว้ก่อน" },
            { "Game saves", "เซฟเกม" }, { "Library and settings", "คลังเกมและการตั้งค่า" }, { "before a restore", "ก่อนกู้คืน" }, { "Restore this backup?", "กู้คืนชุดนี้ไหม" },
            { "The backup of {0} replaces what is there now.", "ข้อมูลปัจจุบันจะถูกแทนที่ด้วยชุดวันที่ {0}" }, { "Close every emulator first.", "ปิดอีมูเลเตอร์ทุกตัวก่อน" }, { "Playlist then opens again.", "จากนั้น Playlist จะเปิดใหม่" },
            { "{0} could not be read. Close every emulator and try again.", "อ่าน {0} ไม่ได้ ปิดอีมูเลเตอร์ทุกตัวแล้วลองอีกครั้ง" }, { "The backup could not be restored: {0}", "กู้คืนไม่สำเร็จ: {0}" },
            { "Restored: {0}.", "กู้คืนแล้ว {0}" }, { "Restored: {0}. {1} could not be written, for example {2}", "กู้คืนแล้ว {0} แต่เขียนไม่ได้ {1} เช่น {2}" },
            { "Backup restored", "กู้คืนเรียบร้อย" }, { "Playlist opens again now.", "Playlist จะเปิดใหม่ตอนนี้" }, { "This is not a backup made by Playlist.", "ไฟล์นี้ไม่ใช่ชุดสำรองของ Playlist" },

            // screensaver
            { "Cover screensaver", "พักหน้าจอเป็นปกเกม" }, { "2 min", "2 นาที" }, { "5 min", "5 นาที" }, { "10 min", "10 นาที" }, { "20 min", "20 นาที" }, { "Preview", "ดูตัวอย่าง" },
            { "Shows the games on this PC one cover at a time when nothing is pressed for this long. Any button, key or mouse movement brings the page back.", "เมื่อไม่ได้กดอะไรนานตามนี้ จะแสดงเกมที่ลงไว้ในเครื่องทีละปก กดปุ่มใดก็ได้หรือขยับเมาส์เพื่อกลับมา" },
            { "No game on this PC has a cover yet.", "ยังไม่มีเกมในเครื่องที่มีปก" },

            // RetroAchievements
            { "Connect your account to see your achievements for emulator games here. The key is encrypted on this PC and sent to RetroAchievements only. Never share it.", "เชื่อมบัญชีเพื่อดู achievement ของเกมอีมูเลเตอร์ที่นี่ คีย์จะถูกเข้ารหัสไว้ในเครื่องนี้และส่งไปที่ RetroAchievements เท่านั้น ห้ามให้คนอื่น" },
            { "To earn achievements, sign in inside the emulator itself. DuckStation, PCSX2 and PPSSPP can do that; the mGBA, melonDS and Mesen programs used here cannot, and Project64 needs a special version.", "ถ้าจะเก็บ achievement ต้องเข้าสู่ระบบในอีมูเลเตอร์เอง DuckStation, PCSX2 และ PPSSPP ทำได้ ส่วน mGBA, melonDS และ Mesen ที่ใช้ที่นี่ยังทำไม่ได้ และ Project64 ต้องใช้รุ่นพิเศษ" },
            { "User name", "ชื่อผู้ใช้" }, { "Connected as {0}.", "เชื่อมต่อแล้วในชื่อ {0}" }, { "Asking RetroAchievements...", "กำลังถาม RetroAchievements..." }, { "RetroAchievements: {0}", "RetroAchievements: {0}" },
            { "Enter your RetroAchievements user name.", "ใส่ชื่อผู้ใช้ RetroAchievements ก่อน" }, { "That does not look like a Web API key. Copy it from the settings page of RetroAchievements.", "ดูไม่เหมือน Web API key คัดลอกใหม่จากหน้าการตั้งค่าของ RetroAchievements" },
            { "RetroAchievements did not accept this key. Check it, or copy it again.", "RetroAchievements ไม่รับคีย์นี้ ตรวจดูหรือคัดลอกใหม่อีกครั้ง" }, { "There is no RetroAchievements user with this name.", "ไม่พบผู้ใช้ชื่อนี้ใน RetroAchievements" },
            { "RetroAchievements has had too many questions for now. Try again later.", "ถาม RetroAchievements ถี่เกินไป ลองใหม่ภายหลัง" }, { "RetroAchievements did not answer as expected.", "RetroAchievements ตอบกลับมาไม่ถูกต้อง" },
            { "Disconnect RetroAchievements?", "ยกเลิกการเชื่อมต่อ RetroAchievements ไหม" }, { "The key is deleted from this PC. Your achievements stay in your account.", "คีย์จะถูกลบออกจากเครื่องนี้ achievement ยังอยู่ในบัญชีของคุณ" },
            { "Choose the game on RetroAchievements", "เลือกเกมใน RetroAchievements" }, { "{0} achievements", "{0} achievement" }, { "None of these", "ไม่มีเกมที่ตรง" },
            { "No game with a name like this has achievements.", "ไม่พบเกมชื่อคล้ายกันที่มี achievement" }, { "RetroAchievements has no achievements for {0}.", "RetroAchievements ไม่มี achievement ของ {0}" },

            // full console mode
            { "Full console mode", "โหมด Full console" },
            { "Closes Windows Explorer while Playlist is open and brings it back when Playlist closes. The taskbar, the Start button and Windows notifications are away in the meantime. If the desktop ever stays away: press Ctrl+Shift+Esc and run explorer.", "ปิด Windows Explorer ระหว่างที่ใช้ Playlist และเปิดกลับเมื่อปิด Playlist ระหว่างนั้นจะไม่มีทาสก์บาร์ ปุ่ม Start และการแจ้งเตือนของ Windows ถ้าเดสก์ท็อปไม่กลับมา ให้กด Ctrl+Shift+Esc แล้วสั่งรัน explorer" },
            { "Full console mode does not work while Playlist runs as administrator. Open it normally.", "โหมด Full console ใช้ไม่ได้เมื่อเปิด Playlist แบบผู้ดูแลระบบ ให้เปิดแบบปกติ" },
            { "A folder window is open, so Windows Explorer stays open for now. It closes once that window is closed.", "มีหน้าต่างโฟลเดอร์เปิดอยู่ จึงยังไม่ปิด Windows Explorer ปิดหน้าต่างนั้นแล้ว Explorer จะปิดตาม" },
            { "Windows Explorer could not be closed, so it stays open. Switch full console mode off and on to try again.", "ปิด Windows Explorer ไม่ได้ จึงเปิดไว้ตามเดิม ปิดแล้วเปิดโหมด Full console เพื่อลองใหม่" },
            { "Bringing back Windows Explorer...", "กำลังเปิด Windows Explorer กลับมา..." },
            { "Choose a folder or game files with the buttons for adding. Each game is sorted by system automatically.", "กดปุ่มเพิ่มแล้วเลือกโฟลเดอร์หรือไฟล์เกม ระบบจะแยกตามเครื่องให้อัตโนมัติ" },

            // file chooser
            { "chosen", "เลือกแล้ว" }, { "Add this folder", "เพิ่มโฟลเดอร์นี้" }, { "Add {0}", "เพิ่ม {0}" }, { "Reading the folder...", "กำลังอ่านโฟลเดอร์..." }, { "This PC", "เครื่องนี้" },
            { "There are no folders in here.", "ไม่มีโฟลเดอร์ย่อยในนี้" }, { "There is nothing to add in here.", "ไม่มีไฟล์ที่เพิ่มได้ในนี้" }, { "Desktop", "เดสก์ท็อป" }, { "Downloads", "ดาวน์โหลด" }, { "Up one level", "ขึ้นไปหนึ่งชั้น" },

            // Wi-Fi and Bluetooth
            { "Windows did not answer in time.", "Windows ไม่ตอบในเวลาที่กำหนด" }, { "Windows did not allow it.", "Windows ไม่อนุญาต" },
            { "Windows does not let Playlist switch this. Allow it under Privacy & security > Radios.", "Windows ไม่ให้ Playlist เปิดปิดส่วนนี้ อนุญาตได้ที่ ความเป็นส่วนตัวและความปลอดภัย > วิทยุ" },
            { "Windows did not allow it. A switch or key on the PC may have turned it off.", "Windows ไม่อนุญาต อาจถูกปิดด้วยสวิตช์หรือปุ่มบนตัวเครื่อง" },
            { "There was no connection. The network may be out of reach, or its password has changed.", "เชื่อมต่อไม่ได้ เครือข่ายอาจอยู่ไกลเกินไปหรือเปลี่ยนรหัสผ่านแล้ว" },
            { "There was no connection. Check the password and try again.", "เชื่อมต่อไม่ได้ ตรวจรหัสผ่านแล้วลองอีกครั้ง" }, { "The password is not right.", "รหัสผ่านไม่ถูกต้อง" }, { "The network is out of reach.", "เครือข่ายอยู่ไกลเกินไป" },
            { "The code did not match.", "รหัสไม่ตรงกัน" }, { "Pairing was cancelled.", "ยกเลิกการจับคู่แล้ว" }, { "The device did not answer. Put it in pairing mode and try again.", "อุปกรณ์ไม่ตอบ ตั้งให้อยู่ในโหมดจับคู่แล้วลองอีกครั้ง" }, { "The device could not be removed.", "นำอุปกรณ์ออกไม่ได้" },
            { "Windows settings", "การตั้งค่าของ Windows" }, { "Turn on", "เปิดใช้งาน" }, { "Turn off", "ปิดใช้งาน" }, { "Turning on...", "กำลังเปิด..." }, { "Turning off...", "กำลังปิด..." }, { "{0} is off.", "{0} ปิดอยู่" },
            { "Disconnect from this network?", "เลิกเชื่อมต่อเครือข่ายนี้ไหม" }, { "Disconnecting...", "กำลังเลิกเชื่อมต่อ..." }, { "Connecting to {0}...", "กำลังเชื่อมต่อ {0}..." },
            { "This network asks for an account. Join it once in the Windows settings; after that it works from here.", "เครือข่ายนี้ต้องใช้บัญชี ให้เชื่อมต่อในการตั้งค่าของ Windows หนึ่งครั้ง หลังจากนั้นใช้จากที่นี่ได้" },
            { "This network has no password, so others nearby may be able to see what you send. Connect anyway?", "เครือข่ายนี้ไม่มีรหัสผ่าน คนใกล้เคียงอาจเห็นข้อมูลที่คุณส่ง จะเชื่อมต่อไหม" },
            { "Password of the network", "รหัสผ่านของเครือข่าย" }, { "Looking for networks...", "กำลังค้นหาเครือข่าย..." }, { "No networks found.", "ไม่พบเครือข่าย" }, { "saved", "บันทึกไว้" }, { "no password", "ไม่มีรหัสผ่าน" },
            { "Show all networks: allow location in Windows", "แสดงทุกเครือข่าย: อนุญาตตำแหน่งที่ตั้งใน Windows" },
            { "These are the networks this PC has saved. Windows counts new networks nearby as your location and hides them while location is off.", "นี่คือเครือข่ายที่เครื่องนี้บันทึกไว้ Windows ถือว่าเครือข่ายใหม่รอบตัวเป็นข้อมูลตำแหน่ง จึงซ่อนไว้เมื่อปิดตำแหน่งที่ตั้ง" },
            { "Connected.", "เชื่อมต่ออยู่" }, { "Switch the device on or press a button on it; it then connects by itself.", "เปิดอุปกรณ์หรือกดปุ่มบนอุปกรณ์ แล้วจะเชื่อมต่อเอง" },
            { "If you remove it, it has to be paired again before it can be used.", "ถ้านำออก ต้องจับคู่ใหม่ก่อนใช้อีกครั้ง" }, { "Remove device", "นำอุปกรณ์ออก" }, { "Removing...", "กำลังนำออก..." },
            { "Does the device show this code?\n{0}", "อุปกรณ์แสดงรหัสนี้ไหม\n{0}" }, { "Yes", "ใช่" }, { "No", "ไม่ใช่" }, { "Type this code on the device, then press Enter there: {0}", "พิมพ์รหัสนี้บนอุปกรณ์แล้วกด Enter ที่อุปกรณ์: {0}" },
            { "Code of the device, often 0000 or 1234", "รหัสของอุปกรณ์ มักเป็น 0000 หรือ 1234" }, { "Pair", "จับคู่" }, { "Pairing with {0}...", "กำลังจับคู่กับ {0}..." },
            { "Reading the devices...", "กำลังอ่านรายการอุปกรณ์..." }, { "Add a device", "เพิ่มอุปกรณ์" }, { "Looking for devices... Put the device in pairing mode.", "กำลังค้นหาอุปกรณ์... ตั้งอุปกรณ์ให้อยู่ในโหมดจับคู่" }, { "No devices yet.", "ยังไม่มีอุปกรณ์" },
            { "Turn Bluetooth off?", "ปิด Bluetooth ไหม" },
            { "Wireless controllers, headphones, mice and keyboards on Bluetooth stop working at once. Bluetooth comes back by itself after 15 seconds unless you choose to keep it off.", "จอย หูฟัง เมาส์ และคีย์บอร์ดที่ต่อผ่าน Bluetooth จะหยุดทำงานทันที Bluetooth จะเปิดกลับเองใน 15 วินาที ถ้าไม่ได้เลือกให้ปิดต่อ" },
            { "Bluetooth is off", "ปิด Bluetooth แล้ว" }, { "It comes back in {0} seconds.", "จะเปิดกลับใน {0} วินาที" }, { "Turn on again", "เปิดกลับ" }, { "Keep it off", "ปิดไว้" }, { "Show", "แสดง" }, { "Hide", "ซ่อน" },
        };
    }

    // {l:Tr 'English text'} in XAML: follows the language while the app runs.
    [MarkupExtensionReturnType(typeof(object))]
    public class Tr : MarkupExtension, IValueConverter
    {
        [ConstructorArgument("key")]
        public string Key { get; set; }
        public bool Upper { get; set; }

        public Tr() { }
        public Tr(string key) { Key = key; }

        public override object ProvideValue(IServiceProvider services)
        {
            return new Binding("Lang") { Source = L.Current, Converter = this, Mode = BindingMode.OneWay }.ProvideValue(services);
        }

        // braces have a meaning in XAML, so they are written as square brackets there
        public object Convert(object value, Type type, object parameter, CultureInfo culture) 
        {
            var text = L.T(Key).Replace("[", "{").Replace("]", "}");
            return Upper ? text.ToUpperInvariant() : text;
        }
        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
    }
}

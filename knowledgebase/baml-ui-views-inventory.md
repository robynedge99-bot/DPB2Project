# Extracted COR20 Resources & WPF `.baml` Views Inventory (`DreamPoeBot.dll`)

> **Source Artifact**: `extracted/DPB2_0.4.5.94/DreamPoeBot.dll` (`COR20 Resources @ file offset 0x494FF8`, `8,773,868` bytes)
> **Extracted Directory**: `extracted/DreamPoeBot_Resources`

---

## 1. Compiled WPF `.baml` Views (`DreamPoeBot.g.resources`, `486,129` Bytes)

| View Name (`.baml`) | Size (Bytes) | Extracted File | UI Role in `DreamPoeBot.exe` |
| :--- | ---: | :--- | :--- |
| `newsettingswindow.baml` | `90,715` | `extracted/DreamPoeBot_Resources/newsettingswindow.baml` | Primary multi-tab Settings window (Bot, Routine, Mover, Plugin, Content, Global, GUI, 3rdParty tabs) |
| `botwindow.baml` | `89,580` | `extracted/DreamPoeBot_Resources/botwindow.baml` | Main operational bot dashboard, log viewer, radar/overlay status, and start/stop controls |
| `thirdpartysettingsgui.baml` | `38,144` | `extracted/DreamPoeBot_Resources/thirdpartysettingsgui.baml` | 3rd-party extension loader (`3rdParty.json`) and Roslyn compilation status panel |
| `mainwindow.baml` | `36,803` | `extracted/DreamPoeBot_Resources/mainwindow.baml` | Primary application shell window |
| `premiumcontentmanagergui.baml` | `28,808` | `extracted/DreamPoeBot_Resources/premiumcontentmanagergui.baml` | DreamAuth store / premium cloud script manager UI |
| `loki/bot/implementation/content/skillblacklist/gui.baml` | `21,795` | `extracted/DreamPoeBot_Resources/loki/bot/implementation/content/skillblacklist/gui.baml` | Built-in Skill Blacklist content plugin UI |
| `updatewindow.baml` | `15,826` | `extracted/DreamPoeBot_Resources/updatewindow.baml` | `DreamUpdater.Core` update prompt & release notes dialog |
| `processselectorwindow.baml` | `14,043` | `extracted/DreamPoeBot_Resources/processselectorwindow.baml` | Path of Exile 2 process attachment & `start_injection_v2` selector |
| `downloadwindow.baml` | `13,200` | `extracted/DreamPoeBot_Resources/downloadwindow.baml` | Update package download progress bar window |
| `globalsettingsgui.baml` | `13,121` | `extracted/DreamPoeBot_Resources/globalsettingsgui.baml` | Global settings panel (`GlobalSettings.Instance`) |
| `guisettingsgui.baml` | `8,954` | `extracted/DreamPoeBot_Resources/guisettingsgui.baml` | UI theme, rendering, and window behavior settings |
| `loginwindow.baml` | `6,812` | `extracted/DreamPoeBot_Resources/loginwindow.baml` | DreamAuth license key login & region selection dialog |
| `configselection.baml` | `6,401` | `extracted/DreamPoeBot_Resources/configselection.baml` | Profile / configuration name selector (`Configuration.Instance`) |
| `languageselection.baml` | `4,884` | `extracted/DreamPoeBot_Resources/languageselection.baml` | UI language selector (`DreamPoeBot.Localization.dll`) |
| `plugintemplategui.baml` | `3,388` | `extracted/DreamPoeBot_Resources/plugintemplategui.baml` | Individual `IPlugin` host container template |
| `contenttemplategui.baml` | `2,914` | `extracted/DreamPoeBot_Resources/contenttemplategui.baml` | Individual `IContent` host container template |
| `currentconfigurationgui.baml` | `1,722` | `extracted/DreamPoeBot_Resources/currentconfigurationgui.baml` | Active configuration summary panel |
| `bottemplategui.baml` | `1,546` | `extracted/DreamPoeBot_Resources/bottemplategui.baml` | `IBot` host container template |
| `movertemplategui.baml` | `1,546` | `extracted/DreamPoeBot_Resources/movertemplategui.baml` | `IPlayerMover` host container template |
| `routinetemplategui.baml` | `1,546` | `extracted/DreamPoeBot_Resources/routinetemplategui.baml` | `IRoutine` host container template |
| `botmanagergui.baml` | `1,532` | `extracted/DreamPoeBot_Resources/botmanagergui.baml` | `BotManager` selection wrapper |
| `movermanagergui.baml` | `1,532` | `extracted/DreamPoeBot_Resources/movermanagergui.baml` | `PlayerMoverManager` selection wrapper |
| `routinemanagergui.baml` | `1,532` | `extracted/DreamPoeBot_Resources/routinemanagergui.baml` | `RoutineManager` selection wrapper |
| `app.baml` | `1,354` | `extracted/DreamPoeBot_Resources/app.baml` | Application-level MahApps.Metro resource dictionaries |

---

## 2. Standalone Embedded Updater (`DreamUpdate.Apply.exe`)

- **Path**: `extracted/DreamPoeBot_Resources/DreamUpdate.Apply.exe`
- **SHA-256**: `dd73826122dceaef3d8526dbc137cb46aef8fad09ea3625fbced2a8792407837`
- **REA Evidence**: `evidence/managed-members-DreamUpdate.Apply-Types.evidence.json` (`ev_871f8a42cdcde7593fbd3ab4c235b3ed14869fca964302d35202544192cbe9a4`)

# Your first DPB2 extensions

New to DPB? Start with the focused **Nearby Alert** course at
https://dreampoebot.com/developers/learn/first-automation . It has its own two-project
download. This full library also includes AcademyNearbyAlert (starting at step 1),
NearbyAlertRule.cs and five complete checkpoints under Lessons/NearbyAlert.

These are original teaching projects, not production automation. The first lesson uses
AcademyObserver + AcademyBot and does not send game input. The separate **AcademyWorkshop**
CAN send one movement or skill request after explicit permission and a button click.
Do not select the workshop until you have read its action instructions below.
Use your normal licensed DPB2 installation and a character/area you choose.
Do not mix this kit with the other product's assemblies.

## What you need

- Windows x64, the .NET 10 SDK (an SDK, not only the runtime), and a code editor.
- The .NET 10 Windows desktop targeting support (DPB2 is not .NET Framework).
- A complete DPB2 installation. Reference its `DreamPoeBot.dll`, `log4net.dll`
  and `Newtonsoft.Json.dll`; do not download substitute DLLs from arbitrary sites.
- For Visual Studio: use a version supporting your installed SDK and the .NET desktop
  development workload. The command-line build below does not require Visual Studio.

The ZIP intentionally contains no DPB binaries, game files, credentials or user settings.

## Build without installing anything

1. Extract this ZIP into a writable development folder outside the DPB installation.
2. Open PowerShell in that folder. Check `dotnet --list-sdks` shows an installed SDK.
3. Run the following, replacing the example path with your actual installation:

```powershell
.\Build.ps1 -DpbDirectory "C:\DPB"
```

If script execution is blocked, do not disable system security policy. You can build
the projects directly:

```powershell
dotnet build .\AcademyObserver\AcademyObserver.csproj -c Release -p:DpbDirectory="C:\DPB"
dotnet build .\AcademyBot\AcademyBot.csproj -c Release -p:DpbDirectory="C:\DPB"
```

For DPB1 with a renamed executable, add `-DpbAssembly "C:\DPB\YourClient.exe"`
to Build.ps1, or `-p:DpbAssembly="C:\DPB\YourClient.exe"` to dotnet build.
DPB2 references the managed `DreamPoeBot.dll`, not the launcher `.exe`.

Successful output is under `artifacts\Plugins\<project-name>\`. Nothing is copied
into DPB automatically. Do not copy the DPB reference assemblies into an extension folder.

## Let your editor recognize the DPB types

The `-DpbDirectory` command-line value applies to that build, not automatically to your
editor. If you want completion and reference resolution while editing, add this inside
the existing `PropertyGroup` in `Directory.Build.props`, before `DpbAssembly`:

```xml
<DpbDirectory Condition="'$(DpbDirectory)' == ''">C:\DPB</DpbDirectory>
```

Use your actual installation folder. If its path contains `&`, write `&amp;` in XML.
The condition still lets the build command override it. A renamed DPB1 executable can
also be specified in the existing `DpbAssembly` property's default value.
Keep this local path out of a package you share with other developers.

Open `AcademyObserver/AcademyObserver.csproj` in Visual Studio, or the extracted root
folder in your editor. Keep the shared props file in place. Restore/build after changing
references. This is a class library: do not expect a standalone application from pressing
Run. Build the DLL, then let your normal DPB host load it as described below.

## Install and get your first visible result

1. Stop the bot and close your test DPB instance normally before replacing DLLs.
2. Copy `artifacts\Plugins\AcademyObserver` and `artifacts\Plugins\AcademyBot`
   into `<your DPB folder>\Plugins`. Keep each DLL inside its matching subfolder:
   `Plugins\AcademyObserver\AcademyObserver.dll`.
3. Start DPB normally. Follow its normal connection workflow; this kit does not perform
   login, connection or process selection for you.
4. Find and enable `AcademyObserver` in the plugin list. With Info logging visible,
   expect `[AcademyObserver] Enabled. Waiting for a bot to call Tick.`
   Use a log filter that includes Info, such as Full or Debug-Info-Warn on the reviewed
   clients. A Debug-only filter can hide these example messages.
5. Select `AcademyBot` in the bot selector, enter an area with your character, and press Start.
6. Expect `[AcademyBot] Started...` and then `[AcademyObserver] Area: <area name>`.
   The line also includes the zone ID and instance hash. It appears on first entry or
   a changed hash/ID, not every tick. An observed loading state resets the observation.
   Names are labels; a new instance can keep the same name. Some special transfers
   share both identifiers, so a real travel workflow also needs an arrival check.
7. Press Stop when finished. No further observer ticks should be produced by AcademyBot.

Change the text `Area: ` in `AcademyObserver.cs`, rebuild, close DPB, replace only your
extension DLL, restart and repeat. Seeing your changed log text proves your own build
is the one you loaded. Do not overwrite a running user's installation.

## Explore the other extension types

- **Routine:** copy/select `AcademyRoutine`. AcademyBot sends the sample-specific logic
  ID `academy.inspect-target`; that request reports a target if one exists but never casts.
  The absence of a monster is a valid result. Other bots may use different logic IDs.
  Its panel can list bound skill slots in the log while AcademyBot runs, without using them.
- **Mover:** copy/select `AcademyMover`. While AcademyBot runs, open the mover's settings
  panel and click **Preview path once**. The UI queues the request; the bot thread reads
  the world and plans a path to a targetable transition. No movement is performed.
  No transition or an unavailable navigation mesh is a valid failure, not a reason to loop.
- **Bot:** read `AcademyBot.cs`: Start creates a coroutine, Tick resumes it and calls the
  sample components, Stop disposes it. Do not replace this with Task.Run or Thread.Sleep.
- **Settings:** enable `AcademySettings` and run AcademyBot. Its WPF panel edits a bounded
  log prefix and interval. Click Save, restart and verify the values were retained.
  The file is `Settings/Academy/Observer.json`, shared by this sample in that client.
- **Tasks:** select `AcademyTasksBot`. It runs an area-report task first, then a throttled
  inventory-report task. It does not drive other plugins, the selected routine or mover.
  `true` from a task means the current iteration was handled; `false` lets the next try.

The teaching bot only dispatches to the kit's exact component names. It does not drive
unrelated extensions. This scope filter is not a security boundary. It will need deliberate
adaptation if you rename components or build a general-purpose bot.

`IPlugin` does not inherit Tick/Start/Stop. The observer explicitly implements
`ITickEvents` and `IStartStopEvents`, and a compatible bot must call those methods.
Enabling a plugin is not the same thing as starting a bot.

## Optional action workshop — read before starting

This is not an autonomous bot. It has no survival or recovery strategy. Use a deliberate
test session that you can observe and stop. A movement or skill request has real in-game
consequences; compilation does not prove it is appropriate for your character or build.

1. Build/install `AcademyWorkshop`, `AcademyRoutine` and `AcademyMover`.
2. Select those exact components before Start. The workshop retains them for that run.
3. For movement, bind the actual Move-only action on the skill bar.
4. For a skill test, list the bound slots in AcademyRoutine first and enter the intended
   slot number (not a key code). The default `-1` deliberately selects no skill.
5. Start AcademyWorkshop in a loaded area. It waits; it does not automatically act.
6. In its panel, check **Allow one-shot game input** and press one action button.
7. Inspect the result. Movement checks displacement after a bounded cooperative wait.
   A skill request logs its API result, not a confirmed hit or kill. No automatic retries.
8. Uncheck permission and Stop when finished. Pending intent is cleared and owned input
   is released. Starting again does not replay an old click.

Permission revocation releases owned input on the next bot tick. The observation wait
checks player readiness, area hash and zone ID between short cooperative delays; an area
change cancels the measurement. One accepted command is never reported as arrival.

The mover's preview button remains read-only. `MoveTowards` itself is a real one-step
request and needs a caller-owned input session. The routine casts only for the explicit
sample ID `academy.attack-once`. A method accepting a request is not proof of game progress.

The workshop refuses to take over an already active input session. Do not work around
this by disabling another component's session. Stop and investigate ownership first.

## If something fails

- **Reference missing:** use the complete correct-product installation and exact path.
- **Cannot find .NET Framework reference assemblies:** you likely selected the DPB1 kit. This DPB2 kit targets net10.0-windows.
- **Cannot load assembly / wrong format:** check product, target framework and x64.
  Rebuild against the same installation you run; don't copy host DLLs into Plugins.
- **Extension not listed:** check matching folder/DLL names, a public concrete class,
  a parameterless constructor, and startup log errors. Restart after replacing a DLL.
- **Enabled but no area line:** choose/start AcademyBot, enable Info logs and enter an area.
  The plugin does not schedule itself, and deliberately skips loading/menu states.
- **Routine has no effect:** AcademyBot observes only. Skill use requires the workshop,
  explicit permission, a button click, a configured slot and an eligible nearby target.
- **Mover reports nothing:** request a preview while AcademyBot runs with AcademyMover selected.
- **Changes don't appear:** verify you copied the newly built DLL to the correct installation.

Full walkthroughs and API cross-links: https://dreampoebot.com/developers

## Verification boundary

These sources were compiled against DPB1 0.3.29.56 and DPB2 0.4.5.103 public assemblies.
A successful build checks contracts, not live gameplay. No live game run is claimed.
Test your changes in your own controlled session and recheck compatibility after updates.

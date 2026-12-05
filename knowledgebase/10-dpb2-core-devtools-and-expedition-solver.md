# 10. DPB2 Core Developer Tools & Expedition Solver Reference

> **Target Environment**: Path of Exile 2 (`PoE2`) & DreamPoeBot2 (`DPB2`)
> **Source Origin**: Official source release posted by **Alcor75** (Lead Developer of DreamPoeBot) on Discord (November 10, 2026).
> **Target Framework**: `.NET 10.0` (`net10.0-windows`), x64, WPF.
> **Source Directory**: [`discord-debug-plugins/sources/`](../discord-debug-plugins/sources/)
> **Deployed Plugins**: `DPB2_Live/Plugins/` & `extracted/DPB2_0.4.5.105/Plugins/`

---

## 1. Executive Summary & Tool Matrix

On November 10, 2026, Alcor75 released the complete, standalone C# source code and project definitions for the 4 core developer plugins powering DPB2. These tools reveal previously hidden runtime mechanisms, including the internal Expedition explosive placement engine, the IngameUi property reverse-engineering scanner, and the live Roslyn C# in-memory compilation pipeline.

| Tool | Directory / Assembly | Primary Role | Key Dependencies | Core Engine Capabilities |
| :--- | :--- | :--- | :--- | :--- |
| **`plg_DevTab`** | [`sources/DevTab/`](../discord-debug-plugins/sources/DevTab/)<br>`plg_DevTab.dll` | In-Game Live C# Script REPL | `Microsoft.CodeAnalysis.CSharp`<br>`ICSharpCode.AvalonEdit` | In-memory compilation via `CSharpCompilation.Create` + `Assembly.Load`; executes dynamic bot tasks and queries without restarting DPB2. |
| **`plg_UIScrapper`** | [`sources/UiScrapper/`](../discord-debug-plugins/sources/UiScrapper/)<br>`plg_UIScrapper.dll` | Visual UI Element Tree & Property Mapper | `DreamPoeBot.dll` | Recursively traverses `LokiPoe.InGameState.UiRoot`, matches arbitrary memory addresses to `IngameUi` properties, dumps element rectangles and text. |
| **`plg_ObjectExplorer`** | [`sources/ObjectExplorer/`](../discord-debug-plugins/sources/ObjectExplorer/)<br>`plg_ObjectExplorer.dll` | Entity & Component Memory Inspector | `MahApps.Metro`<br>`Microsoft.CodeAnalysis` | Categorizes and tracks all `LokiPoe.ObjectManager.Objects` by distance, inspects attached components (`StateMachine`, `Targetable`), filters via live Roslyn lambdas. |
| **`plg_PatherExplorer`** | [`sources/PatherExplorer/`](../discord-debug-plugins/sources/PatherExplorer/)<br>`plg_PatherExplorer.dll` | 2D NavMesh, LOS & Expedition Solver | `SharpDX`<br>`RecastManaged` | Visualizes walkable grid tiles, frontier nodes, terrain polygons, raycasts, and provides the complete mathematical solver for Expedition placement. |

---

## 2. Expedition Placement & Explosive Solver (`RenderExpedition.cs`)

[`RenderExpedition.cs`](../discord-debug-plugins/sources/PatherExplorer/RenderExpedition.cs) reveals how DPB2 models and calculates valid explosive chains:

### 2.1 The `LokiPoe.InstanceInfo.Expedition` Engine
- **Static Accessor**: `LokiPoe.InstanceInfo.Expedition` is a static subsystem providing snapshot queries:
  ```csharp
  if (!LokiPoe.InstanceInfo.Expedition.TryGetSnapshot(out var snapshot) || snapshot.CurrentEncounter == null)
      return;
  ```
- **Planner Instantiation**:
  ```csharp
  if (LokiPoe.InstanceInfo.Expedition.TryCreatePlanner(out var planner))
  {
      // Area hash validation
      if (planner.Snapshot.AreaHash == LokiPoe.LocalData.AreaHash)
      {
          var result = planner.EvaluatePosition(targetVector);
          bool canPlace = result.CanPlace;
          string failureReason = result.Failure;
          IReadOnlyList<Vector2i> path = result.Path;
          float pathLength = result.PathLength;
      }
  }
  ```

### 2.2 Encounter & Charge State Verification
From `Expedition.Snapshot`:
- `snapshot.MaxPlacementDistance`: Integer maximum Euclidean distance between successive explosive links.
- `snapshot.CurrentEncounter.DetonatorPosition`: Coordinate of the starter detonator.
- `snapshot.CurrentEncounter.ChainStartPosition`: Current anchor point (detonator before charge 1; prior charge afterwards).
- `snapshot.CurrentEncounter.MaxExplosives`: Total charges allowed for the current encounter (e.g. 5).
- `snapshot.CurrentEncounter.PlacedExplosives`: List of already locked-in explosive positions.
- `snapshot.CurrentEncounter.ExplosivesRemaining`: Calculated as `MaxExplosives - PlacedExplosives.Count`.
- `snapshot.CurrentEncounter.CanPlaceExplosives`: Boolean flag indicating if active placement is legal.

### 2.3 Five-Charge Input Protocol (`ExpeditionFiveCharges.cs`)
The safe input and confirmation loop for automated explosive placement:
1. **Toggle Placement Mode**:
   ```csharp
   if (!LokiPoe.InGameState.ExplosivePlacementUi.IsPlacementActive)
   {
       LokiPoe.InGameState.ExplosivePlacementUi.TogglePlacement();
   }
   ```
2. **Move Cursor to Target Position**:
   ```csharp
   LokiPoe.Input.MoveMouseToWorldPos("Expedition", targetPosition);
   ```
3. **Verify Indicator Preview**:
   ```csharp
   var indicator = LokiPoe.ObjectManager.GetExpeditionPlacementIndicator();
   if (indicator != null && indicator.IsMarkerEnabled)
   {
       Vector2i landing = indicator.Position;
       if (planner.EvaluatePosition(landing).CanPlace)
       {
           LokiPoe.Input.ClickLMB();
       }
   }
   ```
4. **Confirm Server Placement**: Wait up to 3000ms for `snapshot.CurrentEncounter.PlacedExplosives.Count` to increment and match `landing`.

---

## 3. UI Element Scraper & Property Reverse-Engineering (`UiScrapper`)

[`UIScrapperPluginGui.xaml.cs`](../discord-debug-plugins/sources/UiScrapper/UIScrapperPluginGui.xaml.cs) contains the property reverse-engineering engine used by DPB2 developers to map PoE2 UI controls:

### 3.1 Mapping IngameUi Properties from Memory Addresses
When given an element address in memory (e.g. `0x1E450209A00`), `UIScrapperPlugin` reflects over all properties on `LokiPoe.InGameState.IngameUi`:
```csharp
public static string FindCorrespondingProperty(long address)
{
    var ingameUi = LokiPoe.InGameState.IngameUi;
    if (ingameUi == null) return "IngameUi is null";

    var type = ingameUi.GetType();
    foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
    {
        if (typeof(Element).IsAssignableFrom(prop.PropertyType))
        {
            var elem = prop.GetValue(ingameUi) as Element;
            if (elem != null && elem.Address == address)
                return prop.Name;
        }
    }
    return "Unknown/Dynamic Element";
}
```
This enables finding the exact C# property name representing any onscreen UI box.

### 3.2 Arbitrary Hex Address Inspection
Typing any valid 64-bit hexadecimal address (`0x10000` to `0x7FFFFFFFFFFF`) in the UI Scrapper allows mounting that address directly as an `Element` root:
```csharp
if (TryParseElementAddress(hexInput, out long address))
{
    AddressTree.ShowElement(new Element { Address = address });
}
```

---

## 4. Live Roslyn Script Execution Engine (`DevTab`)

[`DevTab/Gui.xaml.cs`](../discord-debug-plugins/sources/DevTab/Gui.xaml.cs) implements zero-restart dynamic C# execution inside DPB2 via Roslyn:

```csharp
private static void Dev_ExecuteDN8(string className, string code, List<string> userAssemblies)
{
    var references = AppDomain.CurrentDomain.GetAssemblies()
        .Where(asm => !asm.IsDynamic && !string.IsNullOrEmpty(asm.Location))
        .Select(asm => MetadataReference.CreateFromFile(asm.Location))
        .ToList();

    foreach (var assembly in userAssemblies)
    {
        if (File.Exists(assembly))
            references.Add(MetadataReference.CreateFromFile(assembly));
    }

    var syntaxTree = CSharpSyntaxTree.ParseText(code);
    var compilation = CSharpCompilation.Create(
        assemblyName: "DevTabDynamicAssembly" + DateTimeOffset.Now.ToUnixTimeSeconds(),
        syntaxTrees: new[] { syntaxTree },
        references: references,
        options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    using var ms = new MemoryStream();
    var result = compilation.Emit(ms);
    if (!result.Success)
    {
        // Format diagnostics
        throw new Exception(string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
    }

    ms.Seek(0, SeekOrigin.Begin);
    var producedAssembly = Assembly.Load(ms.ToArray());
    var type = producedAssembly.GetType(className);
    var obj = Activator.CreateInstance(type);
    var method = type.GetMethod("Execute");
    var output = method.Invoke(obj, null);
    if (output != null)
    {
        Log.Info(output);
    }
}
```

This pattern allows scripts to execute in background threads or yield inside coroutines while holding references to loaded game objects.

---

## 5. Live Entity & Component Diagnostic Inspector (`ObjectExplorer`)

[`ObjectExplorer/Gui.xaml.cs`](../discord-debug-plugins/sources/ObjectExplorer/Gui.xaml.cs) demonstrates exhaustive type casting and categorization for all PoE2 entity wrappers:

- **Encounter Markers**: `UltimatumChallengeInteractable`, `Monolith`, `MiniMonolith`, `Breach`, `AbyssStartNode`, `Shrine`, `TriggerableBlockage`.
- **Effects & Daemons**: `ServerEffect`, `Effect` (used to detect ground hazards and invisible markers).
- **Core Entities**: `Monster`, `Npc`, `Chest`, `Portal`, `AreaTransition`, `WorldItem`.
- **Dynamic C# Lambda Filtering**: Uses `CSharpScript.EvaluateAsync` to filter the object tree in real time:
  ```csharp
  // Example filter evaluated in GUI
  obj => obj.Distance < 60 && obj.Metadata.Contains("Expedition")
  ```

---

## 6. How to Build & Deploy Updates

To rebuild any of these plugins following source modifications:

```powershell
# Set DPB2 release directory
$dpb2Dir = "<WORKSPACE_ROOT>\extracted\DPB2_0.4.5.105"

# Build all 4 plugins
dotnet build "discord-debug-plugins/sources/PatherExplorer/plg_PatherExplorer.csproj" -c Release "-p:Dpb2Dir=$dpb2Dir"
dotnet build "discord-debug-plugins/sources/DevTab/plg_DevTab.csproj" -c Release "-p:Dpb2Dir=$dpb2Dir"
dotnet build "discord-debug-plugins/sources/ObjectExplorer/plg_ObjectExplorer.csproj" -c Release "-p:Dpb2Dir=$dpb2Dir"
dotnet build "discord-debug-plugins/sources/UiScrapper/plg_UIScrapper.csproj" -c Release "-p:Dpb2Dir=$dpb2Dir"
```

Deployment copies the output DLLs into `DPB2_Live/Plugins/<PluginName>/<PluginName>.dll`.

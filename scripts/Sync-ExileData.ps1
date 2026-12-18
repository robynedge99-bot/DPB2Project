<#
.SYNOPSIS
    Syncs keyless PoE2 game-data JSON files from ExileData (https://data.exiledata.dev)
    with SHA-256 verification, generates compact studio reference files, and refreshes
    evidence/poe2-unique-renderart-catalog.json and evidence/poe2-stat-scales.json.
#>
[CmdletBinding()]
param(
    [string]$Patch = "latest",
    [string]$OutRoot = "",
    [string]$UniqueCatalogPath = "",
    [string]$StatScalesPath = "",
    [switch]$SkipUniqueCatalogUpdate,
    [switch]$IncludePobTree,
    [switch]$RefreshScoutPrices,
    [string]$League = "Conquerors of Wraeclast",
    [string[]]$Files = @(
        "uniques.min.json",
        "unique_details.min.json",
        "stat_value_handlers.min.json",
        "stat_translations/stat_descriptions.min.json",
        "mods.min.json",
        "mods_by_base.min.json",
        "essences.min.json",
        "augments.min.json",
        "liquid_emotions.min.json",
        "world_areas.min.json",
        "endgame_maps.min.json",
        "game_constants.min.json",
        "character_constants.min.json",
        "monsters.min.json",
        "buffs.min.json",
        "base_items.min.json",
        "skill_gems.min.json",
        "skills.min.json",
        "active_skill_types.min.json"
    )
)

$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($OutRoot)) {
    $OutRoot = Join-Path $PSScriptRoot "..\evidence\exiledata\poe2"
}
if ([string]::IsNullOrWhiteSpace($UniqueCatalogPath)) {
    $UniqueCatalogPath = Join-Path $PSScriptRoot "..\evidence\poe2-unique-renderart-catalog.json"
}
if ([string]::IsNullOrWhiteSpace($StatScalesPath)) {
    $StatScalesPath = Join-Path $PSScriptRoot "..\evidence\poe2-stat-scales.json"
}
$baseUrl = "https://data.exiledata.dev"

Write-Host "[Sync-ExileData] Fetching index.json..." -ForegroundColor Cyan
$index = Invoke-RestMethod -Uri "$baseUrl/index.json" -TimeoutSec 20
$resolvedPatch = if ($Patch -eq "latest") { $index.games.poe2.latest } else { $Patch }
if ([string]::IsNullOrWhiteSpace($resolvedPatch)) {
    throw "Could not resolve PoE2 patch version from index.json."
}

$patchDir = Join-Path $OutRoot $resolvedPatch
New-Item -ItemType Directory -Path $patchDir -Force | Out-Null

Write-Host "[Sync-ExileData] Fetching manifest for PoE2 $resolvedPatch..." -ForegroundColor Cyan
$manifestUrl = "$baseUrl/poe2/$resolvedPatch/manifest.json"
$manifest = Invoke-RestMethod -Uri $manifestUrl -TimeoutSec 20
$manifest | ConvertTo-Json -Depth 10 | Set-Content -Path (Join-Path $patchDir "manifest.json") -Encoding UTF8

# Build lookup from file path/min.path -> expected sha256
$expectedHashes = @{}
foreach ($entry in $manifest.files) {
    if ($entry.path -and $entry.sha256) {
        $expectedHashes[$entry.path] = $entry.sha256.ToLowerInvariant()
    }
    if ($entry.min -and $entry.min.path -and $entry.min.sha256) {
        $expectedHashes[$entry.min.path] = $entry.min.sha256.ToLowerInvariant()
    }
}

$downloaded = 0
$cached = 0
foreach ($relPath in $Files) {
    $destPath = Join-Path $patchDir ($relPath -replace '/', '\')
    $destParent = Split-Path -Parent $destPath
    if (-not (Test-Path $destParent)) {
        New-Item -ItemType Directory -Path $destParent -Force | Out-Null
    }

    $expectedSha = $expectedHashes[$relPath]
    if ((Test-Path $destPath) -and $expectedSha) {
        $actualSha = (Get-FileHash -Path $destPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actualSha -eq $expectedSha) {
            $cached++
            continue
        }
    }

    $url = "$baseUrl/poe2/$resolvedPatch/$relPath"
    Write-Host "  Downloading $relPath..." -ForegroundColor Gray
    Invoke-WebRequest -Uri $url -OutFile $destPath -TimeoutSec 60

    if ($expectedSha) {
        $actualSha = (Get-FileHash -Path $destPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actualSha -ne $expectedSha) {
            throw "SHA-256 mismatch for ${relPath}: expected $expectedSha, got $actualSha"
        }
    }
    $downloaded++
}

Write-Host "[Sync-ExileData] PoE2 $resolvedPatch sync complete ($downloaded downloaded, $cached up-to-date) -> $patchDir" -ForegroundColor Green

if ($IncludePobTree -and $manifest.trees -and $manifest.trees.Count -gt 0) {
    foreach ($tree in $manifest.trees) {
        $arcName = $tree.archive.path
        $arcSha = $tree.archive.sha256.ToLowerInvariant()
        $zipPath = Join-Path $patchDir $arcName
        $treeOutDir = Join-Path $patchDir "pob_tree\$($tree.version)"
        $needsDownload = $true
        if (Test-Path $zipPath) {
            $actual = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($actual -eq $arcSha) { $needsDownload = $false }
        }
        if ($needsDownload) {
            Write-Host "[Sync-ExileData] Downloading PoB tree archive $arcName..." -ForegroundColor Cyan
            Invoke-WebRequest -Uri "$baseUrl/poe2/$resolvedPatch/$arcName" -OutFile $zipPath -TimeoutSec 180
            $actual = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($actual -ne $arcSha) {
                throw "SHA-256 mismatch for $arcName"
            }
        }
        if (-not (Test-Path $treeOutDir)) {
            Write-Host "[Sync-ExileData] Extracting $arcName -> $treeOutDir..." -ForegroundColor Cyan
            Expand-Archive -Path $zipPath -DestinationPath $treeOutDir -Force
        }
    }
}

# Generate derived studio reference files (stat scales, crafting reference, areas/maps reference)
$postProcessPy = @'
import json, os, re, sys, urllib.request

patch_dir, catalog_path, stat_scales_path, patch, skip_catalog, refresh_prices, target_league = sys.argv[1:8]
skip_catalog = skip_catalog.lower() == "true"
refresh_prices = refresh_prices.lower() == "true"

def load_json(p):
    with open(p, "r", encoding="utf-8-sig") as f:
        return json.load(f)

# 1. Generate evidence/poe2-stat-scales.json from stat_descriptions.min.json + stat_value_handlers.min.json
handlers_path = os.path.join(patch_dir, "stat_value_handlers.min.json")
stat_desc_path = os.path.join(patch_dir, "stat_translations", "stat_descriptions.min.json")
if os.path.exists(handlers_path) and os.path.exists(stat_desc_path):
    handlers = load_json(handlers_path)
    stat_desc = load_json(stat_desc_path)
    scales = {}
    for entry in stat_desc:
        ids = entry.get("ids") or []
        for lang_block in (entry.get("English") or []):
            ih_list = lang_block.get("index_handlers") or []
            for idx, stat_id in enumerate(ids):
                if idx < len(ih_list) and ih_list[idx]:
                    for hname in ih_list[idx]:
                        h = handlers.get(hname)
                        if not h:
                            continue
                        div = float(h.get("divisor") or 1.0)
                        mul = float(h.get("multiplier") or 1.0)
                        scale = abs(mul / div)
                        if abs(scale - 1.0) > 1e-9:
                            norm_key = re.sub(r"[^a-z0-9]", "", stat_id.lower())
                            if norm_key:
                                scales[norm_key] = round(scale, 8)
    with open(stat_scales_path, "w", encoding="utf-8") as f:
        json.dump(scales, f, indent=2, sort_keys=True)
    print(f"Stat scales written: {len(scales)} normalized stat keys -> {stat_scales_path}")

# 2. Generate crafting-reference.json (mods_by_base + essences + augments + liquid_emotions)
ess_path = os.path.join(patch_dir, "essences.min.json")
aug_path = os.path.join(patch_dir, "augments.min.json")
liq_path = os.path.join(patch_dir, "liquid_emotions.min.json")
mbb_path = os.path.join(patch_dir, "mods_by_base.min.json")
if all(os.path.exists(p) for p in (ess_path, aug_path, liq_path, mbb_path)):
    ess = load_json(ess_path)
    aug = load_json(aug_path)
    liq = load_json(liq_path)
    mbb = load_json(mbb_path)
    crafting_ref = {
        "patch": patch,
        "counts": {
            "essences": len(ess),
            "augments": len(aug),
            "liquid_emotions": len(liq),
            "mod_pool_bases": len(mbb)
        },
        "essences": {k: {"name": v.get("name"), "tier": v.get("tier"), "mods": v.get("mods")} for k, v in ess.items()},
        "augments": {k: {"name": v.get("name"), "type": v.get("type"), "mods": v.get("mods")} for k, v in aug.items()},
        "liquid_emotions": {k: {"name": v.get("name"), "drop_level": v.get("drop_level"), "mods": v.get("mods")} for k, v in liq.items()},
        "mod_pool_base_classes": sorted(list(mbb.keys()))
    }
    craft_out = os.path.join(patch_dir, "crafting-reference.json")
    with open(craft_out, "w", encoding="utf-8") as f:
        json.dump(crafting_ref, f, indent=2)
    print(f"Crafting reference written -> {craft_out}")

# 3. Generate areas-and-maps-reference.json (world_areas + endgame_maps)
wa_path = os.path.join(patch_dir, "world_areas.min.json")
em_path = os.path.join(patch_dir, "endgame_maps.min.json")
if os.path.exists(wa_path) and os.path.exists(em_path):
    wa = load_json(wa_path)
    em = load_json(em_path)
    areas_ref = {
        "patch": patch,
        "counts": {"world_areas": len(wa), "endgame_maps": len(em)},
        "world_areas": {
            k: {
                "id": v.get("id"),
                "name": v.get("name"),
                "act": v.get("act"),
                "area_level": v.get("area_level"),
                "is_town": v.get("is_town", False),
                "has_waypoint": v.get("has_waypoint", False),
                "connections": v.get("connections", [])
            }
            for k, v in wa.items()
        },
        "endgame_maps": em
    }
    areas_out = os.path.join(patch_dir, "areas-and-maps-reference.json")
    with open(areas_out, "w", encoding="utf-8") as f:
        json.dump(areas_ref, f, indent=2)
    print(f"Areas & maps reference written -> {areas_out}")

# 4. Merge GGPK uniques (+ optional live poe2scout.com prices) into poe2-unique-renderart-catalog.json
uniques_path = os.path.join(patch_dir, "uniques.min.json")
details_path = os.path.join(patch_dir, "unique_details.min.json")
if not skip_catalog and os.path.exists(uniques_path) and os.path.exists(details_path):
    uniques = load_json(uniques_path)
    details = load_json(details_path)
    existing = load_json(catalog_path) if os.path.exists(catalog_path) else []

    def norm_art(dds):
        if not dds:
            return ""
        s = dds.replace("\\", "/")
        if s.startswith("Art/"):
            s = s[4:]
        if s.lower().endswith(".dds"):
            s = s[:-4]
        return s

    by_art, by_name = {}, {}
    for item in existing:
        ak = (item.get("RenderArtKey") or "").lower()
        nm = (item.get("Name") or "").lower()
        if ak: by_art[ak] = item
        if nm: by_name[nm] = item

    details_by_name = {(d.get("name") or "").lower(): d for _, d in details.items() if d.get("name")}

    added = updated = 0
    for uid, u in uniques.items():
        name = u.get("name") or u.get("id") or ""
        art_key = norm_art(((u.get("visual_identity") or {}).get("dds_file")) or "")
        if not art_key or not name:
            continue
        det = details.get(uid) or details_by_name.get(name.lower()) or {}
        item_class = u.get("item_class") or det.get("item_class") or ""
        gold_price = det.get("gold_price")

        target = by_art.get(art_key.lower()) or by_name.get(name.lower())
        if target is not None:
            if not target.get("RenderArtKey"):
                target["RenderArtKey"] = art_key
            if gold_price is not None and target.get("GoldPrice") is None:
                target["GoldPrice"] = gold_price
            if item_class and not target.get("ItemClass"):
                target["ItemClass"] = item_class
            updated += 1
        else:
            entry = {
                "UniqueItemId": int(uid) if str(uid).isdigit() else 0,
                "ItemId": int(uid) if str(uid).isdigit() else 0,
                "Name": name,
                "BaseType": item_class,
                "ItemClass": item_class,
                "Category": item_class.lower().replace(" ", "_") if item_class else "unknown",
                "RenderArtKey": art_key,
                "CurrentPriceEx": 0.0,
                "CurrentQuantity": 0,
                "IsChanceable": False,
                "GoldPrice": gold_price,
                "ExileDataPatch": patch,
                "IconUrl": ""
            }
            existing.append(entry)
            by_art[art_key.lower()] = entry
            by_name[name.lower()] = entry
            added += 1

    if refresh_prices:
        try:
            import urllib.parse
            req_l = urllib.request.Request("https://api.poe2scout.com/poe2/Leagues", headers={"User-Agent": "Mozilla/5.0"})
            leagues = json.loads(urllib.request.urlopen(req_l, timeout=15).read().decode("utf-8"))
            active_league = target_league.strip() if target_league.strip() else (next((l.get("Value") for l in leagues if l.get("IsCurrent")), None) or (leagues[0].get("Value") if leagues else None))
            if active_league:
                lg_enc = urllib.parse.quote(active_league)
                req_c = urllib.request.Request(f"https://api.poe2scout.com/poe2/Leagues/{lg_enc}/Items/Categories", headers={"User-Agent": "Mozilla/5.0"})
                cats_resp = json.loads(urllib.request.urlopen(req_c, timeout=15).read().decode("utf-8"))
                unique_cats = [c.get("apiId") for c in (cats_resp.get("unique_categories") or []) if c.get("apiId")]
                if not unique_cats:
                    unique_cats = ["accessory", "armour", "weapon", "flask", "jewel"]
                priced = 0
                for cat in unique_cats:
                    page = 1
                    while True:
                        u_url = f"https://api.poe2scout.com/poe2/Leagues/{lg_enc}/Uniques/ByCategory?category={urllib.parse.quote(cat)}&page={page}&perPage=250"
                        req_u = urllib.request.Request(u_url, headers={"User-Agent": "Mozilla/5.0"})
                        resp = json.loads(urllib.request.urlopen(req_u, timeout=15).read().decode("utf-8"))
                        for row in (resp.get("Items") or []):
                            nm = (row.get("Name") or "").lower()
                            if nm in by_name:
                                if row.get("CurrentPrice") is not None:
                                    by_name[nm]["CurrentPriceEx"] = round(float(row["CurrentPrice"]), 2)
                                if row.get("CurrentQuantity") is not None:
                                    by_name[nm]["CurrentQuantity"] = int(row["CurrentQuantity"])
                                if row.get("IsChanceable") is not None:
                                    by_name[nm]["IsChanceable"] = bool(row["IsChanceable"])
                                if row.get("UniqueItemId") is not None:
                                    by_name[nm]["UniqueItemId"] = int(row["UniqueItemId"])
                                if row.get("ItemId") is not None:
                                    by_name[nm]["ItemId"] = int(row["ItemId"])
                                if row.get("IconUrl") and not by_name[nm].get("IconUrl"):
                                    by_name[nm]["IconUrl"] = row["IconUrl"]
                                priced += 1
                        if page >= int(resp.get("Pages") or 1):
                            break
                        page += 1
                print(f"Refreshed live prices from api.poe2scout.com ({active_league}): {priced} uniques updated.")
        except Exception as ex:
            print(f"Warning: could not refresh poe2scout prices: {ex}")

    with open(catalog_path, "w", encoding="utf-8") as f:
        json.dump(existing, f, indent=4, ensure_ascii=True)
    print(f"Catalog updated: {len(existing)} total entries ({added} added, {updated} matched/enriched from {patch}).")

# 5. Generate daemons-and-debuffs-reference.json (monsters + buffs)
mon_path = os.path.join(patch_dir, "monsters.min.json")
buf_path = os.path.join(patch_dir, "buffs.min.json")
if os.path.exists(mon_path) and os.path.exists(buf_path):
    monsters = load_json(mon_path)
    buffs = load_json(buf_path)
    daemon_kws = ("daemon", "invisible", "volatile", "drowningorb", "manasiphon", "bearer", "offeringspike", "totem")
    daemons = {}
    for k, m in monsters.items():
        kl = k.lower()
        nl = (m.get("name") or "").lower()
        if any(w in kl or w in nl for w in daemon_kws):
            daemons[k] = {"name": m.get("name"), "category": m.get("category"), "tags": m.get("tags", [])}
    debuff_kws = ("ground", "burn", "bleed", "puncture", "corrupted", "siphon", "drown", "volatile", "infusion", "offering", "chill", "freeze", "shock", "poison", "ignite")
    debuffs = {}
    for k, b in buffs.items():
        kl = k.lower()
        nl = (b.get("name") or "").lower()
        if any(w in kl or w in nl for w in debuff_kws):
            debuffs[k] = {"name": b.get("name"), "description": b.get("description")}
    dd_out = os.path.join(patch_dir, "daemons-and-debuffs-reference.json")
    with open(dd_out, "w", encoding="utf-8") as f:
        json.dump({"patch": patch, "counts": {"daemons": len(daemons), "debuffs": len(debuffs)}, "daemons": daemons, "debuffs": debuffs}, f, indent=2)
    print(f"Daemons & debuffs reference written ({len(daemons)} daemons, {len(debuffs)} debuffs) -> {dd_out}")

# 6. Generate base-items-archetypes.json (base_items.min.json)
bi_path = os.path.join(patch_dir, "base_items.min.json")
if os.path.exists(bi_path):
    bi = load_json(bi_path)
    archetypes = {}
    for k, v in bi.items():
        reqs = v.get("requirements") or {}
        s = int(reqs.get("strength") or 0)
        d = int(reqs.get("dexterity") or 0)
        i = int(reqs.get("intelligence") or 0)
        tags = []
        if s > 0: tags.append("str")
        if d > 0: tags.append("dex")
        if i > 0: tags.append("int")
        archetypes[k] = {
            "name": v.get("name"),
            "item_class": v.get("item_class"),
            "drop_level": v.get("drop_level"),
            "width": v.get("inventory_width"),
            "height": v.get("inventory_height"),
            "archetype": "_".join(tags) if tags else "universal",
            "requirements": reqs,
            "tags": v.get("tags", [])
        }
    bi_out = os.path.join(patch_dir, "base-items-archetypes.json")
    with open(bi_out, "w", encoding="utf-8") as f:
        json.dump({"patch": patch, "count": len(archetypes), "base_items": archetypes}, f, indent=2)
    print(f"Base-item archetypes written ({len(archetypes)} bases) -> {bi_out}")

# 7. Generate gems-and-skills-reference.json (skill_gems + skills + active_skill_types)
sg_path = os.path.join(patch_dir, "skill_gems.min.json")
sk_path = os.path.join(patch_dir, "skills.min.json")
ast_path = os.path.join(patch_dir, "active_skill_types.min.json")
if os.path.exists(sg_path) and os.path.exists(sk_path) and os.path.exists(ast_path):
    sg = load_json(sg_path)
    sk = load_json(sk_path)
    ast = load_json(ast_path)
    gems_out = {}
    for k, g in sg.items():
        granted = g.get("granted_skills") or g.get("active_skill") or []
        if isinstance(granted, dict):
            granted = [granted.get("id")] if granted.get("id") else []
        skill_meta = {}
        for sid in (granted if isinstance(granted, list) else [granted]):
            if isinstance(sid, str) and sid in sk:
                s_obj = sk[sid]
                skill_meta[sid] = {
                    "cast_time": s_obj.get("cast_time"),
                    "is_support": s_obj.get("is_support", False),
                    "active_skill_types": (s_obj.get("active_skill") or {}).get("types", []) if isinstance(s_obj.get("active_skill"), dict) else []
                }
        gems_out[k] = {
            "display_name": g.get("display_name") or (g.get("base_item") or {}).get("display_name"),
            "colour": g.get("colour"),
            "is_support": g.get("is_support", False),
            "base_item": (g.get("base_item") or {}).get("id") if isinstance(g.get("base_item"), dict) else g.get("base_item"),
            "skills": skill_meta
        }
    gs_out = os.path.join(patch_dir, "gems-and-skills-reference.json")
    with open(gs_out, "w", encoding="utf-8") as f:
        json.dump({"patch": patch, "counts": {"skill_gems": len(gems_out), "active_skill_types": len(ast)}, "active_skill_types": ast, "skill_gems": gems_out}, f, indent=2)
    print(f"Gems & skills reference written ({len(gems_out)} gems, {len(ast)} skill types) -> {gs_out}")
'@

$postProcessPy | python - $patchDir $UniqueCatalogPath $StatScalesPath $resolvedPatch $SkipUniqueCatalogUpdate.IsPresent $RefreshScoutPrices.IsPresent $League
if ($LASTEXITCODE -ne 0) {
    throw "Post-processing failed with exit code $LASTEXITCODE"
}

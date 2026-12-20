---
trigger: model_decision
description: DPB2 SkillGemPanelUi, SupportGemcuttingUi, Spirit/Cost-Multiplier, and PoE2 0.5.5.10 weapon-granted skill (Sigil of Power, Power Siphon) guardrails.
---

# DPB2 Skill Panel & Support Gemcutting Guardrails

Apply these rules whenever editing `Task.EngraveUncutGem.cs`, inspecting `SkillGemPanelUi`, or recommending PoE2 support gems:

1. **Socket Cut Gems Before Engraving New Uncut Gems**:
   - Always socket any `unequippedCutGem` in inventory *before* engraving the next `uncutSupport` / `uncutSkill` / `uncutSpirit`. Never gate cut-gem socketing behind `uncutSupport == null`, or stacked uncut gems will engrave duplicate supports before `SkillGemPanelUi.Gems` updates.

2. **Never Use `EquipSkillGem(..., false)` as a Dry-Run Filter (`EquipGemResult.None == 0`)**:
   - `EquipGemResult.None` has integer value `0`, so `Convert.ToInt32(dryRun) != 0` never filters incompatible hosts. Enforce deterministic host-compatibility checks (`IsSupportCompatibleWithHostName`) before calling `EquipSkillGem`.

3. **Enforce Spirit-Tightness Guards in Both Cutting and Socketing**:
   - When `LokiPoe.Me.Spirit.Total > 0 && LokiPoe.Me.Spirit.Available <= 10`, block **both** engraving (`HasCompatibleOpenHostSocketForSupport`) and socketing (`FindBestHostGemForSupport`) of flat-Spirit or cost-multiplying aura supports (`Clarity`, `Vitality`, `Cannibalism`, `Herbalism`, `Mysticism`, `Upwelling`, `Strong Hearted`, `Cool Headed`, `Heightened Curse` `140%`, `Magnified Area` `130%`) on active Spirit skills (`Blasphemy`, `Withering Presence`, `Convalescence`, `Ravenous Swarm`).
   - Note that `Withering Presence` has skill types `AffectsPresence, Aura, Buff, Chaos, Duration, Persistent` (no `Area` tag, so `Magnified Area` does not apply); its only beneficial 0-Spirit supports are `Chaos Mastery` and `Prolonged Duration I/II`, while all `Persistent + Buff` supports (`Strong Hearted`, `Mysticism`, `Upwelling`, `Cannibalism` = `+15` Spirit; `Clarity` = `+10` Spirit) add flat Spirit reservation.

4. **Weapon-Granted Skills (`Power Siphon`, `Sigil of Power`) UI Socketing**:
   - Weapon-granted skills do not appear in `SkillGemPanelUi.Gems` or `SkillGemPanelUi.InventoryControl`. To inspect or socket them, walk the open `SkillGemPanelUi` `Element` tree (`Children[0]` = skill header text, `Children[1]` = weapon skill icon, `Children[2..5]` = support sockets 1..4; `sock.IsVisible && !sock.Children[2].IsVisible` = empty unlocked socket) and click `sock.CenterClickLocation()` with `MouseManager`.

5. **Verify Exact PoE2 `0.5.5.10` Skill Tags & Tiers Before Recommending Supports**:
   - Verify exact names/tiers (`I`/`II`/`III`) and compatibility on `https://poe2skills.com` (via `browser` subagent) or `SupportGemcuttingUi` before recommending or adding to `PreferredSupportSkills`.
   - `Power Siphon` is tagged **`Spell, Physical`** (not `Attack` or `Projectile`): `Culling Strike`, `Chain`, `Pierce`, `Rapid Attacks`, and `Heightened Accuracy` are incompatible; valid options include `Rapid Casting I/II/III`, `Execute I/II/III`, `Blind I/II`, `Bounty I/II`, `Mobility`, `Charge Profusion I/II`, and `Innervate`.

6. **Lich Chaos/ED (`Runes of Aldur`) Support, Spirit & Ascendancy Baseline**:
   - **Ascendancy Priority (Trials 1–4):** `Soulless Form` + `Eternal Life` first, then `Crystalline Phylactery` (`+100%` socketed Jewel effect) and `Rupture the Soul` / `Eldritch Empowerment` / `Necromantic Conduit`.
   - **Essence Drain:** `Swift Affliction II`, `Chaos Mastery`, `Considered Casting`, `Deliberation`, `Chain II`/`III`, `Zenith II` / `Sione's Temper`.
   - **Utility & Mana Control:** Link `Contagion` with `Magnified Area II` + `Unleash` + `Efficiency II` + `Prolonged Duration II` / `Rapid Casting II`; link `Despair` with `Heightened Curse` + `Magnified Area II` + `Decaying Hex` + `Hayoxi's Fulmination` + `Prolonged Duration II`; link `Dark Effigy` with `Overabundance II` + `Urgent Totems III` + `Controlled Destruction` + `Execute III`.
   - **Spirit Links:** Keep `Ravenous Swarm` linked with `Withering Touch` + `Culling Strike II` + `Blind II` (0-mana Wither/Blind/Cull + Dark Effigy debuffs), and socket `Clarity II` on `Convalescence` (`Second Wind III` + `Cooldown Recovery II` + `Prolonged Duration II`) or `Withering Presence` rather than reserving a separate aura.

7. **Stash Withdrawal & `SkillGemcuttingUi` Consistency (`HasMissingUnlockedCoreSkills`)**:
   - `HasMissingUnlockedCoreSkills` must return `false`/`false` when `_cachedSocketedGemNames` is empty (`SkillGemPanelUi` not yet inspected) or when `_cachedHostGems.Count >= 9` (all 9 active/spirit gem slots are full); otherwise `TownVendorAndStashTask` withdraws uncut gems only for `EngraveUncutGemTask` to reject and re-stash them in a `UiOscillation` loop.
   - When `SkillGemcuttingUi` selects `"Occult"` first and finds no missing preferred skill, fall back to `"All Gems"` before checking `"Upgrade"` so non-Occult preferred skills (e.g., `Frost Bomb`) are reachable.
   - Check `HasCompatibleOpenHostSocketForSupport` (open socket count + `IsSupportCompatibleWithHostName`) *before* using an `Uncut Support Gem`, and gate `Uncut Spirit Gem` engraving on `_cachedHostGems.Count < 9` plus sufficient free Spirit (`>= 30`, or `>= 60` for `Blink`).
   - **Snapshot `SkillGemPanelUi` Before Opening `SkillGemcuttingUi`:** Opening `SkillGemcuttingUi` closes `SkillGemPanelUi`, making `SkillGemPanelUi.Gems` return empty (`Count == 0`) and `InventoryControl.Inventory` return `null`. Always snapshot `_cachedHostGems`, `_cachedPanelMaxSlots`, and `socketedNames` while `SkillGemPanelUi.IsOpened` is `true` *before* calling `UseItem` on an uncut gem, and refuse to engrave new skills when `_cachedHostGems.Count == 0`.
   - **Pre-Engrave Failure & Curse-Limit Guards:** Before calling `EngraveOrUpgrade()` on a new skill, reject any candidate in `_failedCutGemNames`, respect PoE2's single-curse limit (do not engrave `Temporal Chains` if `Despair` is already socketed), and record `_observedPanelFullAtCount` whenever `PlaceCursorInto` leaves a gem on the cursor.

8. **DeadRabbit `1.0` `Rending Staff` (`Soulrend`) Lich Gem Plan & Clear-Speed Guards**:
   - **Explicit `BuildGemPlan` Sync**: Keep the active `BuildGemPlan` inside `BuildProfiles\Witch_ED_Contagion_Lich_1_0.json` (synced to `BuildProfiles/`, `DPB2_Live`, `0.4.5.104`, `0.4.5.106`, and `0.4.5.107`) aligned with `FallbackChaosDotLichGemPlan` in `Task.EngraveUncutGem.cs` — exclude `Cursed Ground` on `Despair` (use `Efficiency II/I` + `Impending Doom`) and omit unwanted `Unearth` / `Profane Ritual` / `Ravenous Swarm` auto-engraves.
   - **Single-Target Rotation, `Soulrend` Replacement & Dual-Curse Pack Casting**: Once equipped with a **`Rending Staff` (`Soulrend`)**, **`Soulrend` itself consumes `Essence Drain`'s Decay** — drop `Soul Extraction` (frees a gem slot and avoids stationary `650ms` channels) and run **`Dark Effigy` -> `Essence Drain` -> `Contagion` -> `Despair` -> spam `Soulrend`**. When `CurseLimit >= 2` (e.g., `Blasphemy Temporal Chains` + `Despair`), cast `Despair` on `>= 3`-mob packs at `Mana >= 40%` (`ShouldCastDespairOnPack`).
   - **Verified `1.0` Support & Weapon-Set Gotchas**: **`Execute III` works on `Essence Drain` DoT** (empirically frame-tested `+33%` faster kill); **`+2 Projectile Skill Levels`** on gloves scales both `Essence Drain` and `Soulrend`. If a Spirit aura refuses to activate despite free Spirit, verify **both weapon sets' Spirit** and check for unmet attribute requirements (red gem/gear) on the Staff set.
   - **Clear-Speed Routine & Scroll Guards**: Early-exit `TryGetAsalaSandstormShieldAnchor` with `IsAsalaSandstormAreaId` (`G2_*` only — avoids 3x/tick `ObjectManager` scan latency), avoid kiting tiny Normal packs at high HP/ES (`ShouldEscapeNormalPack`), keep non-boss `Contagion` recast cooldown at `4500ms`, and cap `Scroll of Wisdom` pickup across all acts (`>= 20` campaign, `>= 15` Endgame).

9. **Rotation Trash-Gate & Gem-Tier Family Deduplication**:
   - **`Soulrend` Rare+ Gate (`ShouldCastSoulrend`):** Never use `targetRarity >= Rarity.Rare || hasPrimaryDotActive` — `|| hasPrimaryDotActive` causes `Soulrend` to fire on every Normal trash pack right after `Contagion -> Essence Drain`. Gate `Soulrend` strictly to `targetRarity >= Rarity.Rare` (with `hasPrimaryDotActive` as an optional `&&`, not `||`).
   - **Roman-Numeral Gem Family Check (`GemTab`):** When checking whether a cut support gem is already socketed or owned, match by **base gem family** (e.g., `Chain III` satisfies `Chain II`), not exact tier string, so `TownVendorAndStashTask` never withdraws a lower-tier duplicate.

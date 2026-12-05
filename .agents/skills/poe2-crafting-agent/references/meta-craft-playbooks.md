# PoE2 Meta-Crafting Playbooks & DPB2 `0.4.5.106` Coroutine Templates

## 1. Exact Mathematical Formulas (Verified Against CoE2 `0.5.5.5` & Path of Crafting)

1. **Single-Draw Effective Weight & Probability**:
   $$W_{\text{eff}}(m) = W_{\text{base}}(m) \prod_{t \in \text{tags}(m)} M_t, \qquad P(\mathcal{T}) = \frac{\sum_{m \in \mathcal{T}} W_{\text{eff}}(m)}{\sum_{k \in \mathcal{E}} W_{\text{eff}}(k)}$$
   - Eligible pool $\mathcal{E}$ excludes: `k.ilvl > item.ItemLevel`, `k.ilvl < OrbMinLevel`, already-rolled mod families (`modgroup`), full Prefix/Suffix side, and zero-weight base tags.
2. **Tiered Currency `OrbMinLevel` (`L_min`) Cutoffs**:
   - `Orb of Transmutation` / `Orb of Augmentation`: Normal = `0`, **Greater = `44`**, **Perfect = `70`**.
   - `Regal Orb` / `Exalted Orb` / `Chaos Orb`: Normal = `0`, **Greater = `35`**, **Perfect = `50`**.
3. **`Omen of Catalysing Exaltation` Tag Weight Multiplier**:
   - For Catalyst quality $Q \in [0, 20]$: $M(Q) = 1 + 0.20\,Q$ ($5.0\times$ at $20\%$).
   - For Vaal Infuser quality $Q \in (20, 30]$: $M(Q) = 5.0 + 0.12\,(Q - 20)$ ($6.2\times$ at $30\%$).
   - Note: If stacked with `Omen of Greater Exaltation`, Catalyst quality boosts **only the 1st** of the 2 added mods.
4. **Expected Tries, 90th-Percentile Bankroll & Survival-Adjusted EV**:
   $$E[N] = \frac{1}{P}, \qquad N_{90\%} = \left\lceil \frac{\ln(0.10)}{\ln(1 - P)} \right\rceil, \qquad E[\text{TotalCost}] = \frac{C_{\text{base}} + \sum_i E[\text{LoopCost}_i]}{\prod_j S_j}$$
5. **Well of Souls 3-Choice Reveal Split (`DESECRATION_MOD_SPAWN_RATE`)**:
   - `80%` $\to$ `1` Desecrated + `2` Base pool mods
   - `15%` $\to$ `2` Desecrated + `1` Base pool mod
   - `5%` $\to$ `3` Desecrated + `0` Base pool mods
   - `Essence of the Abyss` (`Mark of the Abyssal Lord`): Desecrating removes the Mark, forces the Desecrated mod onto the Mark's side (Prefix/Suffix), and enforces $L_{\min} = \max(L_{\text{bone}}, \lfloor 0.40 \times \text{ilvl} \rfloor)$.

---

## 2. DPB2 `0.4.5.106` Safe Omen + Currency Execution Pattern

```csharp
// Always execute inside an ITask / Coroutine with ProcessHookManager verified:
if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
    return false;

var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
try
{
    // 1. Arm Omen in InventoryControl_Main (if required by step)
    if (omenLocalId > 0)
    {
        var omenRes = mainCtrl.UseItem(omenLocalId);
        await Coroutine.Sleep(180);
        if (omenRes != UseItemResult.None)
            return false;
    }

    // 2. Pick up currency from StashUi.CurrencyTab (or EssenceTab / Inventory) and apply to target item
    var orbRes = currencyCtrl.UseItem(orbLocalId);
    await Coroutine.Sleep(160);
    if (orbRes != UseItemResult.None)
        return false;

    var applyRes = targetContainerCtrl.ApplyCursorTo(targetItemLocalId);
    await Coroutine.Sleep(260);
    return applyRes == ApplyCursorResult.None;
}
finally
{
    // 3. Clear cursor if an orb remained armed on cursor
    if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
    {
        LokiPoe.Input.SimulateKeyEvent(System.Windows.Forms.Keys.Escape, true, false, false);
        await Coroutine.Sleep(120);
    }
    // 4. Mandatory Omen Cleanup: if craft aborted before consuming an armed Omen, right-click it again to disarm!
}
```

---

## 3. Hard Slot & Mod-Pool Exclusions Reference

| Target Class | Hard Engine Rule / Exclusion |
| :--- | :--- |
| **Body Armour, Helmet, Gloves, Boots** | **Zero Desecrated Prefixes exist** (Desecrated mods on armour are **Suffix-only**). Never pair `Omen of Sinistral Necromancy` expecting an Abyssal Prefix. |
| **Sceptres** | **Zero exclusive Desecrated mods** exist, and **cannot roll local Attack Damage** mods (`Spirit` / `Allies in Presence` / `+Minion Skills` only). |
| **Foci (`armour.focus`)** | **Cannot roll `+ to Spirit`**. Rolls `+Spell/Chaos/Elemental Skill Levels`, `Spell Damage`, `Cast Speed`, `ES`, and `Resists`. |
| **Basic & Time-Lost Jewels** | Cap at **`2` Prefixes + `2` Suffixes (`4` total)**; mods are **tierless** (`ilvl 1`), so **never waste `Greater`/`Perfect` orbs on Jewels**. Use `Liquid Emotions` (`Ancient` for Time-Lost) and `Refined` Catalysts. |
| **All Equipment (`Crafted` vs `Desecrated`)** | Max **`1` `Crafted`** mod (from Greater/Perfect/Corrupted Essences) + Max **`1` `Desecrated`** mod (from Bones) simultaneously unless socketed with `Astrid's Creativity` (`+1 Crafted`) or `Omen of Putrefaction` (`6` Desecrated + Corrupted). |

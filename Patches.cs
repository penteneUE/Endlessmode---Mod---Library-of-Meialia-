using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace EndlessMode;

public static class Patches
{
    // ═══ 反射缓存 ═══
    private static Type _lpt;          // LevelPreset
    private static PropertyInfo _objs; // ManagedResources<LevelPreset>.Objects
    private static FieldInfo _lvlName; // LevelPreset.levelName
    private static FieldInfo _isGame;  // LevelPreset.isGameLevel

    private static void Cache()
    {
        if (_lpt != null) return;
        _lpt = AccessTools.TypeByName("Amlos.Levels.LevelPreset");
        if (_lpt == null) return;
        var mrt = typeof(Amlos.Resources.ManagedResources<>).MakeGenericType(_lpt);
        _objs = mrt?.GetProperty("Objects", BindingFlags.Public | BindingFlags.Static);
        _lvlName = _lpt.GetField("levelName", BindingFlags.Public | BindingFlags.Instance);
        _isGame = _lpt.GetField("isGameLevel", BindingFlags.Public | BindingFlags.Instance);
    }

    private static List<object> GameLevels()
    {
        Cache();
        var list = new List<object>();
        if (_objs == null) return list;
        foreach (var o in (_objs.GetValue(null) as IEnumerable) ?? Array.Empty<object>())
            if (o != null && (bool)(_isGame?.GetValue(o) ?? false))
                list.Add(o);
        return list;
    }

    // ═══ Patch 1: TryGetNextLevelPreset — 无限循环 ═══
    public static bool TryGetNextLevelPreset_Prefix(object[] __args, ref bool __result)
    {
        if (!EndlessModePlugin.IsActive) return true;

        var round = __args[0];
        if (round == null) return true;
        var rt = round.GetType();
        int floor = (int)(rt.GetField("floor")?.GetValue(round) ?? 0);
        var layout = rt.GetProperty("Layout")?.GetValue(round);
        if (layout == null) return true;
        int count = (int)(layout.GetType().GetProperty("Count")?.GetValue(layout) ?? 0);
        if (floor < count) return true;

        var levels = GameLevels();
        if (levels.Count == 0) { __args[1] = null; __result = true; return false; }

        var recent = RecentThemes(round, rt);
        var candidates = levels.Where(l => !recent.Contains(_lvlName?.GetValue(l) as string)).ToList();
        if (candidates.Count == 0) candidates = levels;

        long seed = (long)(rt.GetField("seed")?.GetValue(round) ?? 0L);
        var rng = Activator.CreateInstance(AccessTools.TypeByName("Amlos.RNG"), seed + (uint)floor);
        var ni = rng.GetType().GetMethod("NextInt", Type.EmptyTypes);
        __args[1] = candidates[Math.Abs((int)(ni?.Invoke(rng, null) ?? 0)) % candidates.Count];
        __result = true;
        return false;
    }

    // ═══ Patch 2: UpdateDifficulty — 每层 ×1.25 ═══
    public static void UpdateDifficulty_Postfix(int floor, int ongoingDifficulty)
    {
        if (!EndlessModePlugin.IsActive || floor <= 3) return;
        float mul = Mathf.Pow(1.25f, floor - 3);
        try
        {
            var mt = AccessTools.TypeByName("Amlos.Levels.GlobalAttributeModel");
            var gm = AccessTools.TypeByName("Amlos.Models")?.GetMethod("GetModel",
                BindingFlags.Public | BindingFlags.Static)?.MakeGenericMethod(mt);
            var model = gm?.Invoke(null, null);
            if (model == null || mt == null) return;
            ApplyMul(model, mt, "floorBonus", "enemyBonus", mul);
            ApplyMul(model, mt, "levelDifficulty", "enemyBonus", mul);
        }
        catch { /* non-critical */ }
    }

    private static void ApplyMul(object owner, Type ot, string outer, string inner, float mul)
    {
        var of = ot.GetField(outer); if (of == null) return;
        var ov = of.GetValue(owner); if (ov == null) return;
        var inf = ov.GetType().GetField(inner); if (inf == null) return;
        var iv = inf.GetValue(ov); if (iv == null) return;
        var hf = iv.GetType().GetField("enemyHealthMultiplier");
        var df = iv.GetType().GetField("enemyDamageMultiplier");
        if (hf != null) { float v = (float)hf.GetValue(iv); hf.SetValue(iv, (1f + v) * mul - 1f); }
        if (df != null) { float v = (float)df.GetValue(iv); df.SetValue(iv, (1f + v) * mul - 1f); }
        inf.SetValue(ov, iv);
        of.SetValue(owner, ov);
    }

    // ═══ Patch 3: GetFloorConfigurations — +4 房间/层 ═══
    public static void GetFloorConfigurations_Postfix(int floor, ref object __result)
    {
        if (!EndlessModePlugin.IsActive || floor <= 3 || __result == null) return;
        int n = floor - 3;
        try
        {
            var bp = __result.GetType().GetField("mapBuilderParameter")?.GetValue(__result);
            if (bp == null) return;
            var bt = bp.GetType();
            var mn = bt.GetField("minNormalRoom");
            var cb = bt.GetField("mainBranchCombatRoom");
            if (mn != null) mn.SetValue(bp, (int)mn.GetValue(bp) + 3 * n);
            if (cb != null) cb.SetValue(bp, (int)cb.GetValue(bp) + 1 * n);
            __result.GetType().GetField("mapBuilderParameter")?.SetValue(__result, bp);
        }
        catch { /* non-critical */ }
    }

    // ═══ Helpers ═══
    private static HashSet<string> RecentThemes(object round, Type rt)
    {
        var set = new HashSet<string>();
        var floors = rt.GetField("floors")?.GetValue(round) as IList;
        if (floors == null || floors.Count == 0) return set;
        var tf = floors[0]?.GetType()?.GetField("themeName");
        if (tf == null) return set;
        for (int i = floors.Count - 1; i >= Math.Max(0, floors.Count - 2); i--)
        {
            var n = tf.GetValue(floors[i]) as string;
            if (!string.IsNullOrEmpty(n)) set.Add(n);
        }
        return set;
    }

    private static (object, object) PickTwo(List<object> pool, long seed)
    {
        var rng = Activator.CreateInstance(AccessTools.TypeByName("Amlos.RNG"), seed);
        var ni = rng.GetType().GetMethod("NextInt", Type.EmptyTypes);
        int a = Math.Abs((int)(ni?.Invoke(rng, null) ?? 0)) % pool.Count;
        var rest = new List<object>(pool); rest.RemoveAt(a);
        if (rest.Count == 0) rest = pool;
        int b = Math.Abs((int)(ni?.Invoke(rng, null) ?? 0)) % rest.Count;
        return (pool[a], rest[b]);
    }

    // ═══ Patch 4: CalcNextLevel 前台拦截 ═══
    public static bool CalcNextLevel_Prefix(object __instance)
    {
        if (!EndlessModePlugin.IsActive) return true;
        try
        {
            var round = Amlos.Levels.RoundControl.OngoingRound;
            if (round?.Layout == null) return true;
            int next = round.floor;
            int cnt = round.Layout.Count;

            bool boss;
            if (next >= cnt) { boss = true; }
            else
            {
                var lo = round.Layout.GetType().GetProperty("Item")
                    ?.GetValue(round.Layout, new object[] { next });
                var tf = lo?.GetType().GetField("type");
                boss = ((int)(tf?.GetValue(lo) ?? 0) & 4) != 0;
            }
            if (!boss) return true;

            var levels = GameLevels();
            if (levels.Count < 2) return true;
            var recent = RecentThemes(round, round.GetType());
            var candidates = levels.Where(l => !recent.Contains(_lvlName?.GetValue(l) as string)).ToList();
            if (candidates.Count < 2) candidates = levels;

            long seed = (long)(round.GetType().GetField("seed")?.GetValue(round) ?? 0L);
            var (left, right) = PickTwo(candidates, seed + (uint)(next * 2));
            __instance.GetType().GetMethod("SetNextLevel", BindingFlags.Public | BindingFlags.Instance)
                ?.Invoke(__instance, new[] { left, right });
            return false;
        }
        catch { return true; }
    }

    // ═══ Patch 5: LevelGate 安全网 ═══
    public static bool LevelGate_Interact_Prefix(object __instance)
    {
        if (!EndlessModePlugin.IsActive) return true;
        try
        {
            var nlf = __instance.GetType().GetField("nextLevel");
            var nl = nlf?.GetValue(__instance);
            if (_lvlName?.GetValue(nl) as string != "Default") return true;

            var round = Amlos.Levels.RoundControl.OngoingRound;
            var levels = GameLevels();
            if (levels.Count == 0) return true;
            long seed = (long)(round?.GetType().GetField("seed")?.GetValue(round) ?? 0L);
            var rng = Activator.CreateInstance(AccessTools.TypeByName("Amlos.RNG"), seed + (uint)(round?.floor ?? 0));
            var ni = rng.GetType().GetMethod("NextInt", Type.EmptyTypes);
            nlf?.SetValue(__instance, levels[Math.Abs((int)(ni?.Invoke(rng, null) ?? 0)) % levels.Count]);
        }
        catch { }
        return true;
    }

    // ═══ Patch 6: SetNextLevel 终极拦截 ═══
    public static bool SetNextLevel_Prefix(object __instance, object left, object right)
    {
        if (!EndlessModePlugin.IsActive) return true;
        try
        {
            var lname = _lvlName?.GetValue(left) as string;
            var rname = _lvlName?.GetValue(right) as string;
            if (lname != "Default" && rname != "Default" && left != null && right != null) return true;

            var round = Amlos.Levels.RoundControl.OngoingRound;
            if (round?.Layout == null) return true;

            var levels = GameLevels();
            if (levels.Count < 2) return true;
            var recent = RecentThemes(round, round.GetType());
            var candidates = levels.Where(l => !recent.Contains(_lvlName?.GetValue(l) as string)).ToList();
            if (candidates.Count < 2) candidates = levels;

            long seed = (long)(round.GetType().GetField("seed")?.GetValue(round) ?? 0L);
            var (newLeft, newRight) = PickTwo(candidates, seed + (uint)round.floor);

            var st = __instance.GetType();
            st.GetField("leftLevel")?.SetValue(__instance, newLeft);
            st.GetField("rightLevel")?.SetValue(__instance, newRight);
            var lg = st.GetField("left")?.GetValue(__instance);
            var rg = st.GetField("right")?.GetValue(__instance);
            lg?.GetType().GetField("nextLevel")?.SetValue(lg, newLeft);
            rg?.GetType().GetField("nextLevel")?.SetValue(rg, newRight);
            return false;
        }
        catch { return true; }
    }
}

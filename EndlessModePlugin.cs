using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace EndlessMode;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public class EndlessModePlugin : BaseUnityPlugin
{
    public const string PluginGuid = "com.endlessmode.libraryofmeialia";
    public const string PluginName = "无尽模式";
    public const string PluginVersion = "1.0.0";

    public static ConfigEntry<bool> EnabledCfg;
    public static ConfigEntry<KeyboardShortcut> SettleKeyCfg;
    public static bool IsActive => EnabledCfg?.Value ?? false;

    private void Awake()
    {
        EnabledCfg = Config.Bind("General", "EnableEndlessMode", false,
            "启用无尽模式。关闭后新游戏使用原版规则。");

        SettleKeyCfg = Config.Bind("General", "SettlementKey",
            new KeyboardShortcut(KeyCode.K),
            "结算快捷键，无尽模式中按下后确认结算。");

        var harmony = new Harmony(PluginGuid);
        ApplyPatches(harmony);

        var uiHelper = new GameObject("EndlessMode_UIHelper");
        DontDestroyOnLoad(uiHelper);
        uiHelper.AddComponent<EndlessModeUI>();

        Logger.LogInfo($"无尽模式 v{PluginVersion} 已加载");
    }

    private static void ApplyPatches(Harmony harmony)
    {
        // Patch 1 — 无限楼层循环
        var t1 = AccessTools.TypeByName("Amlos.Levels.LevelRoundRuntimeControl");
        if (t1 != null)
        {
            var m1 = AccessTools.Method(t1, "TryGetNextLevelPreset");
            if (m1 != null) harmony.Patch(m1,
                prefix: new HarmonyMethod(typeof(Patches), nameof(Patches.TryGetNextLevelPreset_Prefix)));
        }

        // Patch 2 — 敌人属性递增强化
        var m2 = AccessTools.Method(typeof(Amlos.Levels.LevelControl), "UpdateDifficulty",
            new Type[] { typeof(int), typeof(int) });
        if (m2 != null) harmony.Patch(m2,
            postfix: new HarmonyMethod(typeof(Patches), nameof(Patches.UpdateDifficulty_Postfix)));

        // Patch 3 — 房间数量增加
        var m3 = AccessTools.Method(typeof(Amlos.Levels.LevelDataCollection),
            "GetFloorConfigurations", new Type[] { typeof(int) });
        if (m3 != null) harmony.Patch(m3,
            postfix: new HarmonyMethod(typeof(Patches), nameof(Patches.GetFloorConfigurations_Postfix)));

        // Patch 4 — Stairwell.CalcNextLevel 前台拦截
        var m4 = AccessTools.DeclaredMethod(typeof(Amlos.Maps.Components.Stairwell), "CalcNextLevel");
        if (m4 != null) harmony.Patch(m4,
            prefix: new HarmonyMethod(typeof(Patches), nameof(Patches.CalcNextLevel_Prefix)));

        // Patch 5 — LevelGate 安全网
        var m5 = AccessTools.Method(typeof(Amlos.Fixtures.LevelGate), "Interact");
        if (m5 != null) harmony.Patch(m5,
            prefix: new HarmonyMethod(typeof(Patches), nameof(Patches.LevelGate_Interact_Prefix)));

        // Patch 6 — SetNextLevel 终极拦截（确认有效）
        var m6 = AccessTools.Method(typeof(Amlos.Maps.Components.Stairwell), "SetNextLevel");
        if (m6 != null) harmony.Patch(m6,
            prefix: new HarmonyMethod(typeof(Patches), nameof(Patches.SetNextLevel_Prefix)));
    }
}

/// <summary>
/// 屏幕提示 & 结算快捷键
/// </summary>
public class EndlessModeUI : MonoBehaviour
{
    private GUIStyle _style;
    private bool _pending;

    private void Awake()
    {
        _style = new GUIStyle
        {
            fontSize = 16,
            normal = { textColor = new Color(1f, 1f, 1f, 0.55f) },
            alignment = TextAnchor.LowerCenter
        };
    }

    private void Update()
    {
        if (!EndlessModePlugin.IsActive || _pending) return;

        if (EndlessModePlugin.SettleKeyCfg.Value.IsDown())
        {
            var round = Amlos.Levels.RoundControl.OngoingRound;
            if (round != null && Amlos.Levels.RoundControl.Floor > 0 && !round.IsInTutorial)
            {
                _pending = true;
                Amlos.UI.UIWindow.Confirm(
                    "确定要结算本局吗？\n结算后将记录当前成绩并返回大厅。",
                    () => { _pending = false; Amlos.Levels.RoundControl.CompleteCurrentRound(); },
                    () => { _pending = false; });
            }
        }
    }

    private void OnGUI()
    {
        if (!EndlessModePlugin.IsActive) return;
        var round = Amlos.Levels.RoundControl.OngoingRound;
        if (round == null || Amlos.Levels.RoundControl.Floor <= 0 || round.IsInTutorial) return;

        var key = EndlessModePlugin.SettleKeyCfg.Value.MainKey.ToString();
        var label = $"无尽模式 · 第 {Amlos.Levels.RoundControl.Floor} 层 · 按 [{key}] 结算";
        GUI.Label(new Rect(Screen.width / 2f - 260, Screen.height - 36, 520, 30), label, _style);
    }
}

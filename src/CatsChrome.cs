// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Globalization;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Game.Ui.Kit;
using Meitou.Modding;

public sealed partial class InventoryCats
{
    private const string CatsSkin = "cats-meitou-";
    private const string SliderFraction = "CatsSliderFraction";
    private static PropertyInfo? catsUiMode, catsCanvasTokens, catsCanvasScale;
    private static MethodInfo? catsPlate, catsPaperCard, catsWell, catsForgedPlate, catsSliderGroove, catsSliderKnob;

    private static void InstallCatsChrome(ModContext context)
    {
        var canvas = AccessTools.TypeByName("Meitou.Game.Ui.Kit.KitCanvas");
        var painter = AccessTools.TypeByName("Meitou.Game.Ui.Hud.MeitouControlPainter");
        if (canvas is null || painter is null) return;
        var background = AccessTools.Method(painter, "PaintBackground", [canvas, typeof(UiControl), typeof(UiRect), typeof(Vector2), typeof(string)]);
        catsCanvasTokens = AccessTools.Property(canvas, "Tokens");
        catsCanvasScale = AccessTools.Property(canvas, "Scale");
        catsPlate = AccessTools.Method(canvas, "Plate", [typeof(UiRect), typeof(float), typeof(Vector2), typeof(float?), typeof(bool)]);
        catsPaperCard = AccessTools.Method(canvas, "PaperCard", [typeof(UiRect), typeof(float), typeof(float), typeof(bool)]);
        catsWell = AccessTools.Method(canvas, "Well", [typeof(UiRect), typeof(float)]);
        catsForgedPlate = AccessTools.Method(canvas, "ForgedPlate",
            [typeof(UiRect), typeof(float), typeof(float), typeof(bool), typeof(bool), typeof(bool), typeof(bool)]);
        catsSliderGroove = AccessTools.Method(canvas, "SliderGroove", [typeof(UiRect), typeof(float), typeof(float?)]);
        catsSliderKnob = AccessTools.Method(canvas, "SliderKnobAt", [typeof(UiRect), typeof(bool)]);
        if (background is null || catsCanvasTokens is null || catsCanvasScale is null || catsPlate is null ||
            catsPaperCard is null || catsWell is null || catsForgedPlate is null || catsSliderGroove is null || catsSliderKnob is null) return;

        context.Harmony.Patch(background, prefix: new HarmonyMethod(typeof(InventoryCats), nameof(PaintCatsChrome)));
        catsUiMode = AccessTools.Property(AccessTools.TypeByName("Meitou.Game.PlayerInterface"), "UiMode");
    }

    private static bool UseCatsChrome(object player) => catsUiMode?.GetValue(player) is UiMode.Meitou;

    private static UiControl CatsControl(bool modern, string id, UiRect bounds, string text,
        Vector4 background, string role, bool pickable, float? fraction = null, bool enabled = true)
    {
        var properties = new Dictionary<string, string> { ["FontPixels"] = "14", ["TextAlign"] = "Center VCenter" };
        if (modern && fraction is float amount) properties[SliderFraction] = amount.ToString(CultureInfo.InvariantCulture);
        return new UiControl(id, "TextBox", bounds, text, Action: "", Skin: modern ? CatsSkin + role : "",
            Enabled: enabled, Properties: properties, Background: background, Pickable: pickable)
        {
            TextColour = modern && role == "header" ? new Vector4(.22f, .16f, .12f, 1f) : null
        };
    }

    // Draw native materials and keep the existing inventory hit testing and controls.
    private static bool PaintCatsChrome(object __0, UiControl __1, UiRect __2, Vector2 __3)
    {
        if (!__1.Skin.StartsWith(CatsSkin, StringComparison.Ordinal) ||
            !(__1.Name.StartsWith("cats-box-", StringComparison.Ordinal) ||
              __1.Name.StartsWith("inventory-cats-", StringComparison.Ordinal))) return true;

        var tokens = (UiTokens)catsCanvasTokens!.GetValue(__0)!;
        bool hovered = __1.Enabled && __2.Contains(__3.X, __3.Y);
        switch (__1.Skin)
        {
            case CatsSkin + "frame":
                catsPlate!.Invoke(__0, [__2, tokens.RadiusWindow, new Vector2(-110, -70), null, true]);
                break;
            case CatsSkin + "header":
                catsPaperCard!.Invoke(__0, [__2, tokens.RadiusInner, 1f, false]);
                break;
            case CatsSkin + "well":
                catsWell!.Invoke(__0, [__2, -1f]);
                break;
            case CatsSkin + "button":
                float scale = (float)catsCanvasScale!.GetValue(__0)!;
                catsForgedPlate!.Invoke(__0, [__2, tokens.RadiusButton * scale, hovered ? 1f : 0f, hovered, false, false, !__1.Enabled]);
                break;
            case CatsSkin + "track":
                float.TryParse(__1.Properties.GetValueOrDefault(SliderFraction), NumberStyles.Float, CultureInfo.InvariantCulture, out float fraction);
                catsSliderGroove!.Invoke(__0, [__2, fraction, null]);
                break;
            case CatsSkin + "thumb":
                catsSliderKnob!.Invoke(__0, [__2, hovered]);
                break;
            default:
                return true;
        }
        return false;
    }
}

using System;
using System.Text.RegularExpressions;
using ThePlanetVRafter.Config;
using UnityEngine;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Formats VR controller button icons inline for TextMeshPro using semantic tokens ({vr:...}),
    /// resolving handedness, active laser hand, and controller profile (Meta Quest / PS VR2 / Valve Index).
    /// Always emits icons when VRControlIconAtlas is available, and falls back transparently to text otherwise.
    /// </summary>
    public static class VRInputMarkup
    {
        private const string SpriteVerticalOffsetTag = "<voffset=-0.22em>";
        private const string SpriteVerticalOffsetCloseTag = "</voffset>";

        private static readonly Regex s_TokenRegex =
            new Regex(@"\{vr:([a-z0-9_]+)(?::(#[0-9a-fA-F]{6,8}))?\}", RegexOptions.Compiled);

        public static event Action? OnPresentationChanged;

        public static void NotifyPresentationChanged()
        {
            OnPresentationChanged?.Invoke();
        }

        public static string Glyph(VRInputGlyph glyph, bool compact = false, string? colorHex = null)
        {
            VRInputGlyph resolved = VRInputGlyphResolver.ResolveSemantic(glyph);
            if (!VRControlIconAtlas.IsAvailable)
                return GetPlainLabel(resolved, compact);

            ControllerIconProfile profile = VRControlIconAtlas.EffectiveProfile;

            // Valve Index left controller labels its face buttons A / B rather than X / Y
            if (profile == ControllerIconProfile.ValveIndex)
            {
                if (resolved == VRInputGlyph.ButtonX)
                {
                    if (TryBuildRawSpriteTag("vr_l_controller", colorHex, out string ctrlTag) &&
                        TryBuildRawSpriteTag("vr_btn_a", colorHex, out string aTag))
                    {
                        return SpriteVerticalOffsetTag + ctrlTag + aTag + SpriteVerticalOffsetCloseTag;
                    }
                    return GetPlainLabel(resolved, compact);
                }

                if (resolved == VRInputGlyph.ButtonY)
                {
                    if (TryBuildRawSpriteTag("vr_l_controller", colorHex, out string ctrlTag) &&
                        TryBuildRawSpriteTag("vr_btn_b", colorHex, out string bTag))
                    {
                        return SpriteVerticalOffsetTag + ctrlTag + bTag + SpriteVerticalOffsetCloseTag;
                    }
                    return GetPlainLabel(resolved, compact);
                }
            }

            string spriteName = GetSpriteName(resolved, profile);
            if (TryBuildSpriteTag(spriteName, colorHex, out string tag))
                return tag;

            // Fallback to neutral base name if profile sprite is missing
            string baseName = GetSpriteName(resolved, ControllerIconProfile.MetaQuest);
            if (!string.Equals(baseName, spriteName, StringComparison.Ordinal) &&
                TryBuildSpriteTag(baseName, colorHex, out string fallbackTag))
            {
                return fallbackTag;
            }

            return GetPlainLabel(resolved, compact);
        }

        public static bool TryGetGlyphSprite(VRInputGlyph glyph, out Sprite? sprite)
        {
            VRInputGlyph resolved = VRInputGlyphResolver.ResolveSemantic(glyph);
            ControllerIconProfile profile = VRControlIconAtlas.EffectiveProfile;
            string spriteName = GetSpriteName(resolved, profile);
            if (VRControlIconAtlas.TryGetSprite(spriteName, out sprite))
                return true;

            string baseName = GetSpriteName(resolved, ControllerIconProfile.MetaQuest);
            return !string.Equals(baseName, spriteName, StringComparison.Ordinal) &&
                   VRControlIconAtlas.TryGetSprite(baseName, out sprite);
        }

        /// <summary>
        /// Formats a control badge string for dedicated key pills (slightly enlarged icons when available).
        /// </summary>
        public static string Badge(string template)
        {
            if (string.IsNullOrEmpty(template))
                return string.Empty;

            string formatted = Format(template);
            if (!VRControlIconAtlas.IsAvailable || formatted.IndexOf("<sprite ", StringComparison.Ordinal) < 0)
                return formatted;

            return $"<size=130%>{formatted}</size>";
        }

        /// <summary>
        /// Replaces {vr:token} or {vr:token:#RRGGBB} placeholders with TMP sprite tags (or text fallback).
        /// Fast-paths strings without '{vr:' with zero allocations.
        /// </summary>
        public static string Format(string template)
        {
            if (string.IsNullOrEmpty(template) || template.IndexOf("{vr:", StringComparison.Ordinal) < 0)
                return template;

            return s_TokenRegex.Replace(template, match =>
            {
                string token = match.Groups[1].Value;
                string? colorHex = match.Groups[2].Success ? match.Groups[2].Value : null;
                if (TryParseToken(token, out VRInputGlyph glyph))
                    return Glyph(glyph, compact: false, colorHex: colorHex);

                return match.Value;
            });
        }

        /// <summary>
        /// Replaces {vr:token} placeholders strictly with clean plain text (never emits TMP sprite tags).
        /// </summary>
        public static string FormatPlain(string template)
        {
            if (string.IsNullOrEmpty(template) || template.IndexOf("{vr:", StringComparison.Ordinal) < 0)
                return template;

            return s_TokenRegex.Replace(template, match =>
            {
                string token = match.Groups[1].Value;
                if (TryParseToken(token, out VRInputGlyph glyph))
                {
                    VRInputGlyph resolved = VRInputGlyphResolver.ResolveSemantic(glyph);
                    return GetPlainLabel(resolved, compact: false);
                }

                return match.Value;
            });
        }

        public static string GetPlainLabel(VRInputGlyph glyph, bool compact = false)
        {
            VRInputGlyph resolved = VRInputGlyphResolver.ResolveSemantic(glyph);
            ControllerIconProfile profile = VRControlIconAtlas.EffectiveProfile;

            if (profile == ControllerIconProfile.PSVR2)
            {
                switch (resolved)
                {
                    case VRInputGlyph.ButtonA: return "Cross";
                    case VRInputGlyph.ButtonB: return "Circle";
                    case VRInputGlyph.ButtonX: return "Square";
                    case VRInputGlyph.ButtonY: return "Triangle";
                    case VRInputGlyph.LeftGrip: return "L1";
                    case VRInputGlyph.RightGrip: return "R1";
                    case VRInputGlyph.LeftTrigger: return "L2";
                    case VRInputGlyph.RightTrigger: return "R2";
                }
            }
            else if (profile == ControllerIconProfile.ValveIndex)
            {
                switch (resolved)
                {
                    case VRInputGlyph.ButtonX: return compact ? "L-A" : "A (Left)";
                    case VRInputGlyph.ButtonY: return compact ? "L-B" : "B (Left)";
                }
            }

            return resolved switch
            {
                VRInputGlyph.LeftStick => compact ? "L-Stick" : "Left Stick",
                VRInputGlyph.LeftStickLR => compact ? "L-Stick L/R" : "Left Stick (L/R)",
                VRInputGlyph.LeftStickUD => compact ? "L-Stick U/D" : "Left Stick (U/D)",
                VRInputGlyph.LeftStickUp => compact ? "L-Stick Up" : "Left Stick Up",
                VRInputGlyph.LeftStickDown => compact ? "L-Stick Down" : "Left Stick Down",
                VRInputGlyph.LeftStickLeft => compact ? "L-Stick Left" : "Left Stick Left",
                VRInputGlyph.LeftStickRight => compact ? "L-Stick Right" : "Left Stick Right",
                VRInputGlyph.LeftStickClick => "L3",

                VRInputGlyph.RightStick => compact ? "R-Stick" : "Right Stick",
                VRInputGlyph.RightStickLR => compact ? "R-Stick L/R" : "Right Stick (L/R)",
                VRInputGlyph.RightStickUD => compact ? "R-Stick U/D" : "Right Stick (U/D)",
                VRInputGlyph.RightStickUp => compact ? "R-Stick Up" : "Right Stick Up",
                VRInputGlyph.RightStickDown => compact ? "R-Stick Down" : "Right Stick Down",
                VRInputGlyph.RightStickLeft => compact ? "R-Stick Left" : "Right Stick Left",
                VRInputGlyph.RightStickRight => compact ? "R-Stick Right" : "Right Stick Right",
                VRInputGlyph.RightStickClick => "R3",

                VRInputGlyph.LeftTrigger => compact ? "L-Trigger" : "Left Trigger",
                VRInputGlyph.RightTrigger => compact ? "R-Trigger" : "Right Trigger",
                VRInputGlyph.LeftGrip => compact ? "L-Grip" : "Left Grip",
                VRInputGlyph.RightGrip => compact ? "R-Grip" : "Right Grip",

                VRInputGlyph.ButtonA => "A",
                VRInputGlyph.ButtonB => "B",
                VRInputGlyph.ButtonX => "X",
                VRInputGlyph.ButtonY => "Y",
                VRInputGlyph.LeftMenu => "Left Menu",
                VRInputGlyph.LeftController => compact ? "Left" : "Left Hand",
                VRInputGlyph.RightController => compact ? "Right" : "Right Hand",

                VRInputGlyph.AnyTrigger => compact ? "Trigger" : "Active Trigger",
                VRInputGlyph.AnyGrip => compact ? "Grip" : "Active Grip",
                VRInputGlyph.AnyStick => compact ? "Stick" : "Active Stick",
                VRInputGlyph.AnyStickLR => compact ? "Stick L/R" : "Active Stick (L/R)",
                VRInputGlyph.AnyStickUD => compact ? "Stick U/D" : "Active Stick (U/D)",
                VRInputGlyph.AnyStickUp => "Stick Up",
                VRInputGlyph.AnyStickDown => "Stick Down",
                VRInputGlyph.AnyStickLeft => "Stick Left",
                VRInputGlyph.AnyStickRight => "Stick Right",
                VRInputGlyph.Star => "Star",
                VRInputGlyph.WristWatch => "Wrist Watch",
                _ => resolved.ToString()
            };
        }

        private static bool TryBuildRawSpriteTag(string spriteName, string? colorHex, out string tag)
        {
            if (!VRControlIconAtlas.HasSprite(spriteName))
            {
                tag = string.Empty;
                return false;
            }

            tag = string.IsNullOrEmpty(colorHex)
                ? $"<sprite name=\"{spriteName}\" tint=1>"
                : $"<sprite name=\"{spriteName}\" color={colorHex}>";
            return true;
        }

        private static bool TryBuildSpriteTag(string spriteName, string? colorHex, out string tag)
        {
            if (!TryBuildRawSpriteTag(spriteName, colorHex, out string rawTag))
            {
                tag = string.Empty;
                return false;
            }

            tag = SpriteVerticalOffsetTag + rawTag + SpriteVerticalOffsetCloseTag;
            return true;
        }

        private static string GetSpriteName(VRInputGlyph resolved, ControllerIconProfile profile)
        {
            if (profile == ControllerIconProfile.PSVR2)
            {
                switch (resolved)
                {
                    case VRInputGlyph.ButtonA: return "ps_btn_cross";
                    case VRInputGlyph.ButtonB: return "ps_btn_circle";
                    case VRInputGlyph.ButtonX: return "ps_btn_square";
                    case VRInputGlyph.ButtonY: return "ps_btn_triangle";
                    case VRInputGlyph.LeftGrip: return "ps_l1_trigger";
                    case VRInputGlyph.RightGrip: return "ps_r1_trigger";
                    case VRInputGlyph.LeftTrigger: return "ps_l2_trigger";
                    case VRInputGlyph.RightTrigger: return "ps_r2_trigger";
                }
            }

            return resolved switch
            {
                VRInputGlyph.LeftStick => "vr_l_stick",
                VRInputGlyph.LeftStickLR => "vr_l_stick_lr",
                VRInputGlyph.LeftStickUD => "vr_l_stick_ud",
                VRInputGlyph.LeftStickUp => "vr_l_stick_up",
                VRInputGlyph.LeftStickDown => "vr_l_stick_down",
                VRInputGlyph.LeftStickLeft => "vr_l_stick_left",
                VRInputGlyph.LeftStickRight => "vr_l_stick_right",
                VRInputGlyph.LeftStickClick => "vr_l_stick_click",

                VRInputGlyph.RightStick => "vr_r_stick",
                VRInputGlyph.RightStickLR => "vr_r_stick_lr",
                VRInputGlyph.RightStickUD => "vr_r_stick_ud",
                VRInputGlyph.RightStickUp => "vr_r_stick_up",
                VRInputGlyph.RightStickDown => "vr_r_stick_down",
                VRInputGlyph.RightStickLeft => "vr_r_stick_left",
                VRInputGlyph.RightStickRight => "vr_r_stick_right",
                VRInputGlyph.RightStickClick => "vr_r_stick_click",

                VRInputGlyph.LeftTrigger => "vr_l_trigger",
                VRInputGlyph.RightTrigger => "vr_r_trigger",
                VRInputGlyph.LeftGrip => "vr_l_grip",
                VRInputGlyph.RightGrip => "vr_r_grip",

                VRInputGlyph.ButtonA => "vr_btn_a",
                VRInputGlyph.ButtonB => "vr_btn_b",
                VRInputGlyph.ButtonX => "vr_btn_x",
                VRInputGlyph.ButtonY => "vr_btn_y",
                VRInputGlyph.LeftMenu => "vr_menu",
                VRInputGlyph.LeftController => "vr_l_controller",
                VRInputGlyph.RightController => "vr_r_controller",

                VRInputGlyph.AnyTrigger => "vr_trigger_any",
                VRInputGlyph.AnyGrip => "vr_grip_any",
                VRInputGlyph.AnyStick => "vr_stick_any",
                VRInputGlyph.AnyStickLR => "vr_stick_any_lr",
                VRInputGlyph.AnyStickUD => "vr_stick_any_ud",
                VRInputGlyph.AnyStickUp => "vr_stick_any_up",
                VRInputGlyph.AnyStickDown => "vr_stick_any_down",
                VRInputGlyph.AnyStickLeft => "vr_stick_any_left",
                VRInputGlyph.AnyStickRight => "vr_stick_any_right",
                VRInputGlyph.Star => "vr_star",
                VRInputGlyph.WristWatch => "vr_wrist_watch",
                _ => string.Empty
            };
        }

        private static bool TryParseToken(string token, out VRInputGlyph glyph)
        {
            switch (token)
            {
                case "l_stick": glyph = VRInputGlyph.LeftStick; return true;
                case "l_stick_lr": glyph = VRInputGlyph.LeftStickLR; return true;
                case "l_stick_ud": glyph = VRInputGlyph.LeftStickUD; return true;
                case "l_stick_up": glyph = VRInputGlyph.LeftStickUp; return true;
                case "l_stick_down": glyph = VRInputGlyph.LeftStickDown; return true;
                case "l_stick_left": glyph = VRInputGlyph.LeftStickLeft; return true;
                case "l_stick_right": glyph = VRInputGlyph.LeftStickRight; return true;
                case "l_stick_click":
                case "l3": glyph = VRInputGlyph.LeftStickClick; return true;

                case "r_stick": glyph = VRInputGlyph.RightStick; return true;
                case "r_stick_lr": glyph = VRInputGlyph.RightStickLR; return true;
                case "r_stick_ud": glyph = VRInputGlyph.RightStickUD; return true;
                case "r_stick_up": glyph = VRInputGlyph.RightStickUp; return true;
                case "r_stick_down": glyph = VRInputGlyph.RightStickDown; return true;
                case "r_stick_left": glyph = VRInputGlyph.RightStickLeft; return true;
                case "r_stick_right": glyph = VRInputGlyph.RightStickRight; return true;
                case "r_stick_click":
                case "r3": glyph = VRInputGlyph.RightStickClick; return true;

                case "l_trigger": glyph = VRInputGlyph.LeftTrigger; return true;
                case "r_trigger": glyph = VRInputGlyph.RightTrigger; return true;
                case "l_grip": glyph = VRInputGlyph.LeftGrip; return true;
                case "r_grip": glyph = VRInputGlyph.RightGrip; return true;

                case "dom_trigger": glyph = VRInputGlyph.DominantTrigger; return true;
                case "dom_grip": glyph = VRInputGlyph.DominantGrip; return true;
                case "off_trigger": glyph = VRInputGlyph.OffhandTrigger; return true;
                case "off_grip": glyph = VRInputGlyph.OffhandGrip; return true;

                case "active_trigger": glyph = VRInputGlyph.ActiveLaserTrigger; return true;
                case "inactive_trigger": glyph = VRInputGlyph.InactiveLaserTrigger; return true;
                case "active_grip": glyph = VRInputGlyph.ActiveLaserGrip; return true;

                case "trigger_any": glyph = VRInputGlyph.AnyTrigger; return true;
                case "grip_any": glyph = VRInputGlyph.AnyGrip; return true;
                case "stick_any": glyph = VRInputGlyph.AnyStick; return true;
                case "stick_any_ud": glyph = VRInputGlyph.AnyStickUD; return true;
                case "stick_any_lr": glyph = VRInputGlyph.AnyStickLR; return true;
                case "stick_any_up": glyph = VRInputGlyph.AnyStickUp; return true;
                case "stick_any_down": glyph = VRInputGlyph.AnyStickDown; return true;
                case "stick_any_left": glyph = VRInputGlyph.AnyStickLeft; return true;
                case "stick_any_right": glyph = VRInputGlyph.AnyStickRight; return true;

                case "btn_a":
                case "a": glyph = VRInputGlyph.ButtonA; return true;
                case "btn_b":
                case "b": glyph = VRInputGlyph.ButtonB; return true;
                case "btn_x":
                case "x": glyph = VRInputGlyph.ButtonX; return true;
                case "btn_y":
                case "y": glyph = VRInputGlyph.ButtonY; return true;
                case "menu": glyph = VRInputGlyph.LeftMenu; return true;

                case "l_ctrl": glyph = VRInputGlyph.LeftController; return true;
                case "r_ctrl": glyph = VRInputGlyph.RightController; return true;
                case "dom_ctrl": glyph = VRInputGlyph.DominantController; return true;
                case "off_ctrl": glyph = VRInputGlyph.OffhandController; return true;

                case "star": glyph = VRInputGlyph.Star; return true;
                case "watch": glyph = VRInputGlyph.WristWatch; return true;

                default:
                    glyph = default;
                    return false;
            }
        }
    }
}

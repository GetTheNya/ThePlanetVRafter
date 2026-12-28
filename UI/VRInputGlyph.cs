using ThePlanetVRafter.VR;
using UnityEngine.XR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Physical, neutral, UI, and hand-aware semantic VR controller glyphs.
    /// </summary>
    public enum VRInputGlyph
    {
        // Physical sticks
        LeftStick,
        LeftStickLR,
        LeftStickUD,
        LeftStickUp,
        LeftStickDown,
        LeftStickLeft,
        LeftStickRight,
        LeftStickClick,

        RightStick,
        RightStickLR,
        RightStickUD,
        RightStickUp,
        RightStickDown,
        RightStickLeft,
        RightStickRight,
        RightStickClick,

        // Physical triggers & grips
        LeftTrigger,
        RightTrigger,
        LeftGrip,
        RightGrip,

        // Physical face / menu / controller icons
        ButtonA,
        ButtonB,
        ButtonX,
        ButtonY,
        LeftMenu,
        LeftController,
        RightController,

        // Neutral & UI glyphs
        AnyTrigger,
        AnyGrip,
        AnyStick,
        AnyStickLR,
        AnyStickUD,
        AnyStickUp,
        AnyStickDown,
        AnyStickLeft,
        AnyStickRight,
        Star,
        WristWatch,

        // Hand-aware semantic glyphs (resolved dynamically)
        DominantTrigger,
        DominantGrip,
        OffhandTrigger,
        OffhandGrip,
        DominantController,
        OffhandController,
        ActiveLaserTrigger,
        ActiveLaserGrip,
        InactiveLaserTrigger
    }

    internal static class VRInputGlyphResolver
    {
        public static VRInputGlyph ResolveSemantic(VRInputGlyph glyph)
        {
            return glyph switch
            {
                VRInputGlyph.DominantTrigger => VRControllerManager.IsLeftHanded ? VRInputGlyph.LeftTrigger : VRInputGlyph.RightTrigger,
                VRInputGlyph.DominantGrip => VRControllerManager.IsLeftHanded ? VRInputGlyph.LeftGrip : VRInputGlyph.RightGrip,
                VRInputGlyph.OffhandTrigger => VRControllerManager.IsLeftHanded ? VRInputGlyph.RightTrigger : VRInputGlyph.LeftTrigger,
                VRInputGlyph.OffhandGrip => VRControllerManager.IsLeftHanded ? VRInputGlyph.RightGrip : VRInputGlyph.LeftGrip,
                VRInputGlyph.DominantController => VRControllerManager.IsLeftHanded ? VRInputGlyph.LeftController : VRInputGlyph.RightController,
                VRInputGlyph.OffhandController => VRControllerManager.IsLeftHanded ? VRInputGlyph.RightController : VRInputGlyph.LeftController,
                VRInputGlyph.ActiveLaserTrigger => VRControllerManager.ActiveUiLaserNode == XRNode.LeftHand ? VRInputGlyph.LeftTrigger : VRInputGlyph.RightTrigger,
                VRInputGlyph.ActiveLaserGrip => VRControllerManager.ActiveUiLaserNode == XRNode.LeftHand ? VRInputGlyph.LeftGrip : VRInputGlyph.RightGrip,
                VRInputGlyph.InactiveLaserTrigger => VRControllerManager.ActiveUiLaserNode == XRNode.LeftHand ? VRInputGlyph.RightTrigger : VRInputGlyph.LeftTrigger,
                _ => glyph
            };
        }
    }
}

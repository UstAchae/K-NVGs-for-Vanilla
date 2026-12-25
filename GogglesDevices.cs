using System;
using UnityEngine;

namespace KNvgsVanilla;

// The eyepieces of the goggles this mod knows, by their models: where each tube's lens and eyecup are and what field it
// shows. (From VanillaGoggles.cs as 2.1.0 has it, whole, also what later steps use: the pods, the sealed cups, the
// other mods' devices. The game's own models are the same on SPT 5.0.0, compared 2026-12-23.)
internal static partial class VanillaGoggles
{
    private struct Tube
    {
        internal Vector3 Centre;   // on the lens's axis, where its eyecup's opening is narrowest
        internal Vector3 Normal;   // the axis, toward the eye; the tube looks along its opposite
        internal Vector3 Lens;     // the lens's centre on the floor, where it is not the device's FloorDepth under the Centre
        internal float LensRadius; // that lens's radius (0: the device's, under the Centre)
    }

    // One head-mounted night-vision model's eyepieces, measured from the game's model in its LOD0 mesh's frame
    // (metres; for every one the eye side is +Y). Each lens is a circle painted on the floor of its eyepiece; the
    // eyecup's opening narrows the view of it, at the Centre's level and again at the top of the rim. The four tubes
    // come an eyecup's two after each other; an eyecup with one lens lists it twice, a monocular all four times. Every
    // circle is the one through the outermost vertices of the model's ring it stands for (the lens's edge, the
    // opening's narrowest ring, the rim's), its centre and plane fitted to that ring, so it reaches all of the ring.
    private sealed class Device
    {
        internal string Node = "";
        internal Tube[] Tubes = Array.Empty<Tube>();
        internal float LensRadius;                 // the painted lens, on the floor
        internal float FloorDepth;                 // the floor under the Centres, along the axes
        internal float OpeningRadius;              // the opening at the Centres' level (an eyecup with two lenses: around both)
        internal float RimHeight, RimRadius;       // the top of the eyecup's rim above that, and the opening there
        internal Vector2 CardSize;                 // half of the card the lens map draws over an eyecup
        internal float CardRaise;                  // how far above the rim that card must go to clear the device
        internal bool Monocular => Tubes[0].Centre == Tubes[2].Centre;
        internal bool Thermal;                     // a thermal device: its picture is our thermal camera's (NightVisionThermal)
        internal bool Sealed;                      // its eyecups close against the face (NightVisionShade)
        internal float CupHeight;                  // a sealed eyecup's flared rim above the Centre, along the axis
        internal bool CupYields;                   // a soft eyecup: it gives against the face, the eye is not held at its lip (KeptClear)
        internal Vector4 CupRadii0, CupRadii1;     // its inner radius at 0, 5, 10, 20 mm and at 30, 40 mm above the Centre
        internal bool Fusion;                      // another mod may lay its picture into the eyepieces (EyepieceFusion)
        internal int[]? FusionTubes;               // the tubes it goes into; null: those of the right eyepiece
        // A screen behind the eyepieces, not a tube's cone: its field's width and height in degrees (zero: the cone below).
        internal Vector2 FieldRect;
        internal float FieldDegrees = 60f;         // the tubes' whole field (each eyepiece shows this cone about its axis; EyepieceFusion.FieldInMainUv)
        internal float SideDegrees;                // how far outward the side tubes (1, 3) look from their centre ones (0, 2); zero: as their glasses stand
        // Eyecups that come off (an item of their own in a slot under the device's node, CupSlot): their root's name starts
        // with CupNode. A device with CupNode set is this entry only while its cups are on (CupOff false) or off (true).
        internal string CupSlot = "", CupNode = "";
        internal bool CupOff;
        // Eyepieces that swing away on hinges of their own (the ENVG-B's pods, K-ENVG-B): each a node under the device's,
        // its turn identity while the eyepiece is down before the eye. Each tube goes with the pod nearest it across.
        internal string[] Pods = Array.Empty<string>();
        internal string[] CupPods = Array.Empty<string>();   // the eyecups' own node on each pod, in the same order
        // The pods' swing (NightVisionPods.cs): how far up, in degrees (0: this mod does not turn them); each pod's axis,
        // in its own frame, in the same order; and whether the goggle's own mod turns them until it hands them over.
        internal float PodSwing;
        internal Vector3[] PodAxes = { Vector3.up, Vector3.down };
        internal bool PodsOwnMod;
        // A model whose pods are plain meshes with no hinge of their own (the PVS-31A's): a node is made for each pod at
        // its hinge (NightVisionPods.EnsurePivots: name, the hinge's place in the frame of the parts' parent, the parts
        // by name), the parts hung on it, and it is what turns (its name among Pods).
        internal (string name, Vector3 at, string[] parts)[] Pivots = Array.Empty<(string, Vector3, string[])>();
        // Where Node is itself one of those parts, the node the device's frame is taken from in its place: one that
        // stands still, in the same pose (the model's parts all share one).
        internal string? Frame;
    }

    // Whether a device's removable eyecups are on it (its cup slot holds an active node by their name).
    private static bool HasCups(Transform node, Device known)
    {
        Transform? slot = node.Find(known.CupSlot);
        if (slot == null)
            return false;
        for (int i = 0; i < slot.childCount; i++)
        {
            Transform cup = slot.GetChild(i);
            if (cup.gameObject.activeInHierarchy && cup.name.StartsWith(known.CupNode, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    // The device found is the entry for the other state of its eyecups (put on or taken off since).
    // A device put away (its model swapped for one with or without the eyecups, the old one gone to the pool emptied of them)
    // is not this: it is looked for again as any device put away is.
    private static bool CupsChanged() => _body != null && _body.gameObject.activeInHierarchy && _device.CupNode.Length > 0 && HasCups(_body, _device) == _device.CupOff;

    private static Tube At(float x, float y, float z) => new Tube { Centre = new Vector3(x, y, z), Normal = Vector3.up };

    // The PVS-14's one eyepiece: its Centre at the lens's crown, the lens the dome's 60-sided edge 4.59 mm under it,
    // the dome tilted 0.3 degrees.
    private static readonly Tube Pvs14 = new Tube
    {
        Centre = new Vector3(0.01596f, 0.05146f, -0.02294f), Normal = new Vector3(0.0027f, 1f, 0.0046f),
        Lens = new Vector3(0.01595f, 0.04687f, -0.02296f), LensRadius = 0.01511f,
    };

    private static readonly string[] EnvgbPods = { "envgb_pod_L", "envgb_pod_R" };
    private static readonly string[] EnvgbCupPods = { "envgb_eyecup_pod_L", "envgb_eyecup_pod_R" };
    // This frame's eyepiece swung up while the other is down (null otherwise), by its pod's name and its eyecup's.

    // The ENVG-B's two entries, its eyecups on and off: all they share is set here, once, each giving only what its
    // eyecups make different (where the opening narrowest is, the rim over it, the card over that).
    private static Device Envgb(bool cupOff, float centreY, float floorDepth, float openingRadius, float rimHeight, float rimRadius, float card)
    {
        const float x = 0.03077f, z = -0.07569f;
        return new Device
        {
            Node = "nvg_envgb_psq42_LOD0", CupSlot = "mod_eyecup", CupNode = "envgb_eyecup", CupOff = cupOff,
            Fusion = true, FieldDegrees = 40f, Pods = EnvgbPods, CupPods = EnvgbCupPods, PodSwing = 90f, PodsOwnMod = true,
            Tubes = new[] { At(-x, centreY, z), At(-x, centreY, z), At(x, centreY, z), At(x, centreY, z) },
            LensRadius = 0.0149f, FloorDepth = floorDepth, OpeningRadius = openingRadius, RimHeight = rimHeight, RimRadius = rimRadius,
            CardSize = new Vector2(card, card),
        };
    }

    // With its eyecups on, they close against the face.
    private static Device EnvgbCupsOn()
    {
        Device device = Envgb(cupOff: false, centreY: 0.02204f, floorDepth: 0.0055f, openingRadius: 0.0144f, rimHeight: 0.0285f, rimRadius: 0.0287f, card: 0.031f);
        device.Sealed = true;
        // (On alone, 1.8.200, there was no picture: the lens map's card stayed above the rim, behind the eye. With the card
        // brought down before the eye, 1.8.202: DrawLensMap.)
        device.CupYields = true;
        device.CupHeight = 0.0285f;
        device.CupRadii0 = new Vector4(0.0144f, 0.0217f, 0.0223f, 0.0251f);
        device.CupRadii1 = new Vector4(0.0287f, 0.0287f, 0f, 0f);
        return device;
    }

    private static readonly Device[] Devices =
    {
        // GPNVG-18: the tubes look along -Y, the mount is toward +Z. Each eyecup holds two lenses side by side, painted
        // on its floor as two overlapping circles making an "8", under a clear plate; floor and plate bend from facing
        // straight back over the centre tube to facing 26.5 degrees outward over the side tube. The floor's two ends
        // are the "8"'s outer arcs: each lens is the circle through its end's vertices, in that end's plane (the centre
        // lens 18.61 mm, the side lens 18.88 mm), its Centre the centre of the plate's end above it, 8.1 mm up and up
        // to half a millimetre to one side. The plate is the eyecup's top, its edge at most 19.7 mm from the line
        // between its ends' centres; its ends stand up to 4.5 mm above its middle, which the card clears. The left
        // eyecup's floor sits 0.53 mm left of the right one's mirror image.
        new Device
        {
            // 40 degrees to a tube and 97 to the four, as the real one (the user's, 2026-12-20): the side tubes look 28.5
            // outward, where the model's eyecups bend 26.5. Their glasses stay as the model has them.
            Node = "nvg_l3_gpnvg-18_anvis_LOD0", FieldDegrees = 40f, SideDegrees = 28.5f,
            Tubes = new[]
            {
                new Tube { Centre = new Vector3(0.02695f, 0.04766f, -0.07570f), Normal = new Vector3(0.0013f, 1f, -0.0043f), Lens = new Vector3(0.02718f, 0.03956f, -0.07568f), LensRadius = 0.01861f },
                new Tube { Centre = new Vector3(0.05039f, 0.05317f, -0.07576f), Normal = new Vector3(-0.4468f, 0.8946f, -0.0038f), Lens = new Vector3(0.05353f, 0.04568f, -0.07586f), LensRadius = 0.01888f },
                new Tube { Centre = new Vector3(-0.02695f, 0.04766f, -0.07570f), Normal = new Vector3(-0.0013f, 1f, -0.0043f), Lens = new Vector3(-0.02771f, 0.03956f, -0.07568f), LensRadius = 0.01861f },
                new Tube { Centre = new Vector3(-0.05039f, 0.05317f, -0.07576f), Normal = new Vector3(0.4468f, 0.8946f, -0.0038f), Lens = new Vector3(-0.05407f, 0.04568f, -0.07586f), LensRadius = 0.01888f },
            },
            FloorDepth = 0.0081f, OpeningRadius = 0.0197f, RimHeight = 0f, RimRadius = 0.0197f,
            CardSize = new Vector2(0.035f, 0.023f), CardRaise = 0.005f,
        },
        // F-PANO (K-FPANO's item, 0.1.2; its frame the GPNVG-18's): an oval rubber eyecup a side, 16.5 mm deep, over a window
        // of two panes meeting at a crease, the centre tube's flat and the side tube's turned 28.7 degrees inward (as the
        // GPNVG-18's floor bends, 26.5); a domed lens of 15.85 mm on each, the two an "8". Each lens as that mod has it
        // (item/nodes.json, eyepieceLenses); each Centre on the lens's axis at the eyecup's rim (y 0.0505), the opening
        // there about 58 by 40 mm: the cup's own walls, drawn with the device, keep the rest out. Its thermal is the right
        // centre tube's (the first here), laid in by K-FPANO's client once that registers for this device (EyepieceFusion).
        new Device
        {
            // 40 degrees to a tube and 97 to the four, as the real one and the GPNVG-18 (the user's, 2026-12-20).
            Node = "nvg_fpano_LOD0", FieldDegrees = 40f, SideDegrees = 28.5f, Fusion = true, FusionTubes = new[] { 0 },
            Tubes = new[]
            {
                new Tube { Centre = new Vector3(0.03025f, 0.0505f, -0.07555f), Normal = Vector3.up, Lens = new Vector3(0.03025f, 0.0340f, -0.07555f), LensRadius = 0.01585f },
                new Tube { Centre = new Vector3(0.04453f, 0.0505f, -0.07555f), Normal = new Vector3(-0.4802f, 0.8771f, 0f), Lens = new Vector3(0.0506f, 0.03942f, -0.07555f), LensRadius = 0.01585f },
                new Tube { Centre = new Vector3(-0.03025f, 0.0505f, -0.07555f), Normal = Vector3.up, Lens = new Vector3(-0.03025f, 0.0340f, -0.07555f), LensRadius = 0.01585f },
                new Tube { Centre = new Vector3(-0.04453f, 0.0505f, -0.07555f), Normal = new Vector3(0.4802f, 0.8771f, 0f), Lens = new Vector3(-0.0506f, 0.03942f, -0.07555f), LensRadius = 0.01585f },
            },
            FloorDepth = 0.0165f, OpeningRadius = 0.021f, RimHeight = 0f, RimRadius = 0.021f,
            CardSize = new Vector2(0.034f, 0.024f), CardRaise = 0.004f,
        },
        // PNV-10T: two straight eyepiece tubes (16-sided), 10.75 mm deep, with a rolled rubber rim; the lens is the
        // glass of the tube's floor out to where it meets the wall, the Centre at the tube's top, the rim the roll's inner
        // edge.
        new Device
        {
            Node = "nvg_alfa_pnv-10t_LOD0", FieldDegrees = 40f,   // (40 degrees for every two-tube goggle and the PVS-14: the user's, 2026-11-22, "都改成 40°")
            Tubes = new[] { At(-0.03358f, 0.06246f, -0.03527f), At(-0.03358f, 0.06246f, -0.03527f), At(0.03666f, 0.06246f, -0.03527f), At(0.03666f, 0.06246f, -0.03527f) },
            LensRadius = 0.01573f, FloorDepth = 0.01075f, OpeningRadius = 0.01573f, RimHeight = 0.00324f, RimRadius = 0.01708f,
            CardSize = new Vector2(0.0205f, 0.0205f),
        },
        // PNV-57E: small lenses at the bottom of short 12-sided tubes, a thick rubber ring around each. The lens is the
        // glass, a low cone out to where it meets the wall, its plane taken there; the Centre at the tube's top, the rim
        // the ring's inner lip.
        new Device
        {
            Node = "Item_equipment_nightvision_57E_part_01_LOD0", FieldDegrees = 40f,
            Tubes = new[] { At(-0.03576f, 0.01333f, -0.08095f), At(-0.03576f, 0.01333f, -0.08095f), At(0.03576f, 0.01333f, -0.08095f), At(0.03576f, 0.01333f, -0.08095f) },
            LensRadius = 0.01062f, FloorDepth = 0.00528f, OpeningRadius = 0.01062f, RimHeight = 0.00227f, RimRadius = 0.01148f,
            CardSize = new Vector2(0.0155f, 0.0155f),
        },
        // Armasight N-15: a chamfer round each eyepiece, then a deep flared rubber eyecup. The model has no glass: the
        // lens is the chamfer's hole (a decagon, its corners 16.48 mm out), so the picture covers all of it; the
        // opening is the chamfer's top.
        new Device
        {
            Node = "nvg_armasight_n-15_LOD0", Sealed = true, FieldDegrees = 40f,
            CupHeight = 0.031f, CupRadii0 = new Vector4(0.0242f, 0.0252f, 0.0259f, 0.0282f), CupRadii1 = new Vector4(0.0294f, 0.0294f, 0f, 0f),
            Tubes = new[] { At(-0.03026f, 0.04487f, -0.02086f), At(-0.03026f, 0.04487f, -0.02086f), At(0.03026f, 0.04487f, -0.02086f), At(0.03026f, 0.04487f, -0.02086f) },
            LensRadius = 0.01648f, FloorDepth = 0.0025f, OpeningRadius = 0.02001f, RimHeight = 0.0175f, RimRadius = 0.0245f,
            CardSize = new Vector2(0.027f, 0.027f),
        },
        // L3Harris PVS-31A (a mod's): two pods on a bridge, short straight 24-sided eyepiece tubes with a thin lip. The
        // lens is the glass of the tube's floor out to where it meets the wall, the Centre at the tube's top, the rim the
        // lip's inner edge. Usually hung on a TATM, which is adjusted to bring the eyepieces to the eyes
        // (NightVisionMount).
        new Device
        {
            // (Its tubes' real field, 40 degrees, as the PVS-14's below.)
            Node = "nvg_l3_pvs31a_device_01_LOD0", FieldDegrees = 40f,
            // Its pods swing up sideways (1.9.53, the user's, 2026-11-27: "能不能把 PVS-31A 也改成这种可以水平翻上的"):
            // each about the barrel at its end of the bridge, fore and aft through (0.0343, -0.0301) from the model's
            // origin, right above its tube (a circle fitted to the bridge's arm end: 6.5 mm across the barrel, the
            // tube 42 mm under it), outward and up by a quarter turn, as the real one's stow. The model has no hinge
            // nodes: one is made for each pod. Node is the right pod's own mesh, so the frame is the bridge's.
            Frame = "nvg_l3_pvs31a_mount_LOD0", PodSwing = 90f, PodAxes = new[] { Vector3.back, Vector3.forward },
            Pods = new[] { "Justachae pod L", "Justachae pod R" },
            Pivots = new[]
            {
                ("Justachae pod L", new Vector3(-0.0343f, -0.0301f, 0f), new[] { "nvg_l3_pvs31a_device_02_LOD0", "nvg_l3_pvs31a_device_02_LOD1" }),
                ("Justachae pod R", new Vector3(0.0343f, -0.0301f, 0f), new[] { "nvg_l3_pvs31a_device_01_LOD0", "nvg_l3_pvs31a_device_01_LOD1" }),
            },
            Tubes = new[] { At(-0.03481f, 0.06356f, -0.07219f), At(-0.03481f, 0.06356f, -0.07219f), At(0.03480f, 0.06356f, -0.07223f), At(0.03480f, 0.06356f, -0.07223f) },
            LensRadius = 0.01336f, FloorDepth = 0.00687f, OpeningRadius = 0.01336f, RimHeight = 0.00109f, RimRadius = 0.01366f,
            CardSize = new Vector2(0.016f, 0.016f),
        },
        // SPI T-7 thermal goggles: one sensor seen through two eyepieces, each a domed lens deep in a tube under a
        // soft eyecup. The Centre is at the tube's narrow lip, the floor at the lens's 16-sided edge, the rim the
        // eyecup's first ring.
        new Device
        {
            // (Its picture over the whole of each glass, 1.9.24: a screen behind an eyepiece, not a tube's cone. With the
            // 60 degrees every device has unless it says otherwise, the eye 7 mm from a glass 64 degrees wide to each
            // side saw the cone's edge inside the glass, the glass grey beyond it: arcs along the top and bottom of the
            // picture, the user's, 2026-11-25, "夜视仪画面周围有什么东西把画面挡住了"; still there in the screen saved
            // with 1.9.23, so not the turned lines 1.9.22 took them for.)
            // The field of the SPI T7's wide lens (1.9.26, at the user's word, 2026-11-25: "把模组的 T-7 做成那颗"): 8.5 mm,
            // 50 by 35 degrees, a 320x240 sensor's picture on a screen (SPI's data sheet; its standard 25 mm lens is 17
            // by 12, some three times magnified, which nobody walks with; the game's goggles show the scene at its own
            // size). Shown at its own size: 50 by 35 degrees of what lies ahead, dark around it within the glass.
            Node = "thermal_spi_t7_LOD0", Thermal = true, Sealed = true, FieldDegrees = 150f, FieldRect = new Vector2(50f, 35f),
            CupHeight = 0.039f, CupRadii0 = new Vector4(0.0243f, 0.0253f, 0.0276f, 0.029f), CupRadii1 = new Vector4(0.0308f, 0.0318f, 0f, 0f),
            Tubes = new[] { At(-0.03063f, 0.05866f, -0.04368f), At(-0.03063f, 0.05866f, -0.04368f), At(0.03003f, 0.05866f, -0.04368f), At(0.03003f, 0.05866f, -0.04368f) },
            LensRadius = 0.01432f, FloorDepth = 0.00913f, OpeningRadius = 0.01636f, RimHeight = 0.00537f, RimRadius = 0.02433f,
            CardSize = new Vector2(0.026f, 0.026f),
        },
        // AN/PSQ-42 ENVG-B (K-ENVG-B's): two I2 tubes, each eyepiece a glass disc 14.9 mm across its 1 mm dome deep in a
        // rubber eyecup: the cup narrows to a 14.4 mm throat 5 mm over the glass, then flares to 28.7 mm at its lip,
        // 33.5 mm over the glass. The Centre is at the throat, the lens the disc's edge. Its thermal picture is the
        // other mod's, laid into the tubes' (EyepieceFusion).
        EnvgbCupsOn(),
        // The ENVG-B with its eyecups taken off: the glass under the tube's bare mouth, 1.2 mm over the glass's crown, its
        // opening 13.7 mm across inside a 14.9 mm lip.
        Envgb(cupOff: true, centreY: 0.01824f, floorDepth: 0.0017f, openingRadius: 0.0137f, rimHeight: 0f, rimRadius: 0.0149f, card: 0.018f),
        // AN/PVS-14: a monocular, its eyepiece lens bulging out of stepped rings, no eyecup to hide it.
        new Device
        {
            // Its tube's real field, 40 degrees (1.9.2): at the 60 every device without a figure has, the glass was lit
            // out to some 62 degrees, as near the eye as it stands, and a clip-on's true 30 degrees (K-ECOTI's) stood at
            // half the picture's width, three quarters of it on the real thing (the user's, 2026-11-22: "我感觉 ECOTI 现在
            // 没有 30，看起来很小", then "那就是 PVS-14 错了").
            Node = "nvg_pvs_14_LOD0", FieldDegrees = 40f,
            Tubes = new[] { Pvs14, Pvs14, Pvs14, Pvs14 },
            FloorDepth = 0.00459f, OpeningRadius = 0.05f, RimHeight = 0f, RimRadius = 0.05f,
            CardSize = new Vector2(0.016f, 0.016f),
        },
    };
    // The eyepieces' optics: the exit pupil an eye relief out from the plate, made generous enough that the camera,
    // further back than an eye would be, sees the whole lens from where it sits; and how much light the lens keeps at
    // its rim.
    private const float EyeRelief = 0.025f, ExitPupil = 0.02f, ExitPupilEdge = 0.005f, RimLight = 0.35f;
    // On a mount that can be set, as the real one (dev.47, the user's, 2026-12-24: raised or lowered, the picture did not
    // change at all): the PVS-14's 14 mm across, its edge as soft as an eye's own pupil in the dark is wide (5 mm). Across,
    // each eye is taken to be at its own lens, up to PupilAcross: the eyes' views stop short of it (EyeShift).
    private const float SetExitPupil = 0.007f, SetExitPupilEdge = 0.0025f, PupilAcross = 0.013f;
}

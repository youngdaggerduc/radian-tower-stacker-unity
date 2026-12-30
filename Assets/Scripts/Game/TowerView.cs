using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Radian
{
    /// <summary>Draws one TowerSim: the stack, the crane load, projectiles and pickups, and the collapse.</summary>
    public sealed class TowerView : MonoBehaviour
    {
        const int RubblePieces = 26, DetailedBays = 7, DeckColliders = 4;

        readonly List<BayRig> stack = new List<BayRig>();
        readonly List<Settle> settles = new List<Settle>();   // one per bay, null once at rest
        readonly List<BoxCollider> decks = new List<BoxCollider>();
        readonly Dictionary<int, Transform> movers = new Dictionary<int, Transform>();
        readonly HashSet<int> seen = new HashSet<int>();
        readonly List<int> stale = new List<int>();
        readonly MaterialSet towerMaterials = new MaterialSet(), loadMaterials = new MaterialSet(), icyMaterials = new MaterialSet { Frost = 0.6f };
        readonly MaterialSet movers3d = new MaterialSet();
        readonly LoadDynamics load = new LoadDynamics();
        readonly TowerRipple ripple = new TowerRipple();
        BayRig active, preview;
        Transform guide;
        SpriteRenderer[] guideMarks;
        Light pulse;
        float pulseAge = 9, pulseStrength;
        /// <summary>Set by the game: 0 calm to 1 about to fall. Makes the lamps falter.</summary>
        public float Danger;
        /// <summary>Wind on loose things, about -1 to 1.</summary>
        public float Wind;
        Transform cable, trolley, beam, hook;
        Transform[] slings;
        Camera previewCamera;
        TowerSim sim;
        Color[] nextPalette, activePalette;
        PieceSpec previewSpec;
        float towerGlow, hookX, railClear = 2.5f;
        bool collapsed;

        public RenderTexture PreviewTexture { get; private set; }
        public CollapseDirector Rubble { get; private set; }

        public void Init()
        {
            Rubble = new GameObject("Rubble").AddComponent<CollapseDirector>();
            Rubble.transform.SetParent(transform, false);
            Rubble.Init(towerMaterials);

            cable = new MeshBuilder().Tube(Vector3.zero, Vector3.up, 0.045f, Brand.Ink).Build("Cable", transform).transform;
            var crane = new MaterialSet();
            trolley = ModelLibrary.Create("Site/CraneTrolley", transform, crane).transform;
            hook = ModelLibrary.Create("Site/CraneHook", transform, crane).transform;
            slings = new Transform[4];
            for (int i = 0; i < 4; i++) slings[i] = new MeshBuilder().Tube(Vector3.zero, Vector3.up, 0.028f, Brand.Ink, Surface.Steel, 5).Build("Sling", transform).transform;
            beam = new GameObject("Crane beam").transform;
            beam.SetParent(transform, false);
            for (int i = -10; i < 10; i++)
                ModelLibrary.Create("Site/CraneBeam", beam, crane).transform.localPosition = new Vector3(i * 4, 0, 0);

            // Where the load will come down if it is let go now. It carries some of its swing, so that isn't straight below.
            guide = new GameObject("Landing guide").transform;
            guide.SetParent(transform, false);
            guideMarks = new SpriteRenderer[3];
            for (int i = 0; i < 3; i++) guideMarks[i] = AddSprite(guide, Brand.Pixel, new Color(1.6f, 2.2f, 2.4f, 0.75f), 1, 2);

            pulse = new GameObject("Pulse").AddComponent<Light>();
            pulse.transform.SetParent(transform, false);
            pulse.type = LightType.Point;
            pulse.color = Brand.Hex(0xffb850);
            pulse.range = 13;
            pulse.enabled = false;

            // Sparks and chips bounce off the top few decks.
            for (int i = 0; i < DeckColliders; i++)
            {
                var d = new GameObject("Deck collider").AddComponent<BoxCollider>();
                d.transform.SetParent(transform, false);
                decks.Add(d);
            }

            PreviewTexture = new RenderTexture(256, 256, 24) { antiAliasing = 4 };
            previewCamera = new GameObject("Preview camera").AddComponent<Camera>();
            previewCamera.transform.SetParent(transform, false);
            previewCamera.transform.position = new Vector3(-3.5f, -496f, -11f);
            previewCamera.transform.LookAt(new Vector3(0, -499.6f, 0));
            previewCamera.fieldOfView = 34;
            previewCamera.farClipPlane = 40;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = Brand.Hex(0x1c2431);
            previewCamera.targetTexture = PreviewTexture;
            // A light forward renderer of its own: the full pipeline would be wasted on a thumbnail.
            var data = previewCamera.GetUniversalAdditionalCameraData();
            data.SetRenderer(1);
            data.renderShadows = false;
            data.renderPostProcessing = true;
            data.volumeLayerMask = 1 << 4;   // its own volume: tone mapping only
        }

        static Color[] RandomPalette() => Random.value < 0.15f ? Brand.PiecePalettes[0] : Brand.PiecePalettes[Random.Range(0, Brand.PiecePalettes.Length)];

        public void Bind(TowerSim next)
        {
            foreach (var g in stack) Destroy(g.gameObject);
            Rubble.Clear();
            foreach (var t in movers.Values) Destroy(t.gameObject);
            stack.Clear(); movers.Clear(); settles.Clear();
            if (active) Destroy(active.gameObject);
            if (preview) Destroy(preview.gameObject);
            active = preview = null;
            ModelLibrary.ForgetBays();
            collapsed = false;
            towerGlow = 0;
            pulseAge = 9;
            Danger = 0;
            towerMaterials.SetLamps(1); icyMaterials.SetLamps(1);
            sim = next;
            nextPalette = RandomPalette();
            AddToStack(PieceFactory.Build(sim.Pieces[0].Spec, sim.Pieces[0].Scale, Brand.PiecePalettes[0], transform, towerMaterials), null);
        }

        void AddToStack(BayRig bay, Settle settle)
        {
            stack.Add(bay);
            settles.Add(settle);
            bay.SetDetailed(true);
            // Further down than anyone can see, one mesh per bay is enough.
            int far = stack.Count - 1 - DetailedBays;
            if (far >= 0) stack[far].SetDetailed(false);
        }

        public void OnSpawn()
        {
            if (active) Destroy(active.gameObject);
            activePalette = nextPalette;
            nextPalette = RandomPalette();
            active = PieceFactory.Build(sim.ActiveSpec, sim.ActiveScale, activePalette, transform, loadMaterials);
            active.SetDetailed(true);
            load.Reset(sim.ActiveX);
            if (preview) Destroy(preview.gameObject);
            preview = PieceFactory.Build(sim.NextSpec, sim.NextScale, nextPalette, transform, loadMaterials);
            preview.transform.position = new Vector3(0, -500 - sim.NextSpec.Height / 2, 0);
            // Frame small and large pieces alike, while leaving big ones looking a little bigger.
            float reach = Mathf.Lerp(6.5f, Mathf.Max(sim.NextWidth, sim.NextSpec.Height), 0.8f);
            previewCamera.transform.position = new Vector3(0, -500, 0) + new Vector3(-0.28f, 0.3f, -1).normalized * reach * 2.3f;
            previewCamera.transform.LookAt(new Vector3(0, -500, 0));
        }

        public void OnLanded()
        {
            var piece = sim.Pieces[sim.Pieces.Count - 1];
            var under = sim.Pieces[sim.Pieces.Count - 2];
            // The very load that was on the hook joins the tower, with its lamps still swinging.
            var bay = active ? active : PieceFactory.Build(piece.Spec, piece.Scale, activePalette, transform, towerMaterials);
            active = null;
            bool icy = sim.Level == Level.Ice;
            bay.Use(icy ? icyMaterials : towerMaterials);
            if (icy) bay.Ice();
            Decorate(bay.transform, piece, sim.Floors);
            if (sim.Floors % 3 == 1 && piece.Height > 2.4f) bay.AddCable(Random.value < 0.5f ? -1 : 1);

            float rel = piece.X - under.X, weight = piece.Mass;
            int side = rel < 0 ? -1 : 1;
            float left = Mathf.Max(-piece.Width / 2, under.X - under.Width / 2 - piece.X), right = Mathf.Min(piece.Width / 2, under.X + under.Width / 2 - piece.X);
            var settle = new Settle(left, right, TowerSim.Overhang(rel, piece.Width, under.Width), side, weight);
            settle.Touched = bay.Jolt;
            AddToStack(bay, settle);
            bay.Jolt(1.3f);
            for (int i = 2; i <= DetailedBays && i <= stack.Count; i++) stack[stack.Count - i].Jolt(weight * 1.5f / i);
            ripple.Hit((0.55f + Mathf.Min(1.2f, Mathf.Abs(rel) * 0.7f)) * weight, side);
        }

        /// <summary>The cold reaches the top of the tower.</summary>
        public void Freeze()
        {
            for (int i = Mathf.Max(0, stack.Count - 3); i < stack.Count; i++) { stack[i].Use(icyMaterials); stack[i].Ice(); }
        }

        /// <summary>Follows a spot on the side of the top bay, wherever the tower sways to, for as long as it stands.</summary>
        public System.Func<Vector3?> SideSpot(int side)
        {
            var of = sim;
            float up = Random.Range(0.55f, 0.85f);
            return () => sim != of || collapsed || stack.Count < 2 ? (Vector3?)null
                : stack[^1].transform.TransformPoint(side * (stack[^1].Width / 2 + 0.1f), stack[^1].Spec.Height * up, -0.6f);
        }

        /// <summary>Sets the loose things on the top bays swinging. Nothing the rules know about moves.</summary>
        public void Rattle() { for (int i = Mathf.Max(0, stack.Count - 3); i < stack.Count; i++) stack[i].Jolt(0.9f); }

        /// <summary>A wave of light that runs down the tower from a perfect landing.</summary>
        public void Pulse(int combo) { pulseAge = 0; pulseStrength = Mathf.Min(1.6f, 0.7f + combo * 0.12f); }

        /// <summary>A random spot on a joint near the top, for bolts and dust when the tower is in trouble.</summary>
        public Vector3 WeakSpot()
        {
            int i = Mathf.Max(1, stack.Count - Random.Range(1, 6));
            if (i >= stack.Count) return new Vector3(0, sim.TowerHeight, 0);
            return stack[i].transform.TransformPoint(Random.Range(-0.5f, 0.5f) * stack[i].Width, 0.05f, 0);
        }

        static void Decorate(Transform t, StackedPiece p, int floor)
        {
            float x = p.Width / 2, plateSize = Mathf.Clamp(p.Height / 3f, 0.6f, 1);
            if (floor % 5 == 0)
            {
                var at = new Vector3(0, p.Height * 0.5f, -1.12f);
                // Never over the name on a sign: hang it small on the corner post instead.
                if (p.Spec.Type == PieceType.Sign) { plateSize = 0.6f; at = new Vector3(-x + 0.4f, 0.4f, -1.25f); }
                var plate = new MeshBuilder().Box(at, new Vector3(1.7f, 1.0f, 0.06f) * plateSize, Brand.Hazard).Build("Floor plate", t);
                WorldText.Create(plate.transform, floor.ToString(), at + Vector3.back * 0.04f, new Vector2(1.5f, 0.9f) * plateSize, Brand.Ink);
            }
            if (floor % 10 == 0)
            {
                int side = floor % 20 == 0 ? 1 : -1;
                var c = floor % 20 == 0 ? Brand.Orange : Brand.Purple;
                new MeshBuilder().Tube(new Vector3(side * x, p.Height * 0.5f, -0.9f), new Vector3(side * (x + 1.6f), p.Height * 0.5f + 1.6f, -0.9f), 0.05f, Brand.Steel)
                    .Box(new Vector3(side * (x + 1.75f), p.Height * 0.5f + 0.9f, -0.9f), new Vector3(1.1f, 1.2f, 0.05f), c, Surface.Cloth).Build("Flag", t);
            }
        }

        public void OnMissed(int side)
        {
            if (!active) return;
            Rubble.Tumble(active, side);
            active = null;
        }

        /// <summary>The load was struck by something travelling in this direction.</summary>
        public void KickLoad(float direction) => load.Kick(direction);

        /// <summary>Hands the top of the tower over to rigid-body physics.</summary>
        /// <param name="record">Keep it for a replay.</param>
        public void Collapse(int side, bool record)
        {
            collapsed = true;
            if (active) { Destroy(active.gameObject); active = null; }
            towerMaterials.SetLamps(1);
            int first = Mathf.Max(1, stack.Count - RubblePieces);
            var bays = new List<BayRig>();
            for (int i = first; i < stack.Count; i++)
            {
                stack[i].transform.localScale = Vector3.one;
                stack[i].Glow(Color.black);
                bays.Add(stack[i]);
            }
            stack.RemoveRange(first, stack.Count - first);
            settles.RemoveRange(first, settles.Count - first);
            if (record) Rubble.Replay.Record();
            Rubble.Collapse(bays, side);
        }

        public void Render(Vector3 activePos, float activeTilt, float dt)
        {
            ripple.Tick(dt);
            if (preview) preview.Model.Warm();
            pulseAge += dt;
            for (int i = Mathf.Max(0, stack.Count - 60); i < stack.Count; i++)
            {
                var p = sim.Pieces[i];
                var t = stack[i].transform;
                float bend = collapsed ? 0 : 1;
                int depth = stack.Count - 1 - i;
                var (shift, roll, press) = ripple.Sample(depth);
                var place = new Vector3(p.X + sim.BendOffset(p.BaseY) * bend + shift, p.BaseY, 0);
                float turn = -sim.BendAngle(p.BaseY + p.Height / 2) * bend + p.Tilt + roll;
                if (settles[i] is Settle settle)
                {
                    settle.Tick(dt);
                    var (offset, rock) = settle.Pose();
                    place += offset; turn += rock;
                    if (settle.Resting) settles[i] = null;
                }
                t.localPosition = place;
                t.localRotation = Quaternion.Euler(0, 0, turn);
                t.localScale = new Vector3(1, 1 - press * 0.3f, 1);
                stack[i].Tick(Wind, dt);
                // The perfect-drop wave: a bright front that fades as it runs down.
                float wave = pulseAge - depth / 20f;
                stack[i].Glow(wave > 0 && wave < 0.8f && depth < 16 && !collapsed
                    ? Brand.Orange * (Mathf.Exp(-wave * 7) * Mathf.Exp(-depth * 0.12f) * pulseStrength * 1.0f) : Color.black);
            }
            float down = sim.TowerHeight - pulseAge * 70;
            pulse.enabled = !collapsed && pulseAge < 0.9f;
            pulse.intensity = 32 * pulseStrength * Mathf.Exp(-pulseAge * 3.2f);
            pulse.transform.localPosition = new Vector3(sim.TargetX, down, -3.2f);
            for (int i = 0; i < decks.Count; i++)
            {
                int k = stack.Count - 1 - i;
                decks[i].enabled = k >= 0 && !collapsed;
                if (k < 0) continue;
                decks[i].transform.SetPositionAndRotation(stack[k].transform.position, stack[k].transform.rotation);
                decks[i].center = new Vector3(0, sim.Pieces[k].Height - 0.1f, 0);
                decks[i].size = new Vector3(sim.Pieces[k].Width, 0.2f, 2.1f);
            }
            // Failing power: mostly on, with short dips that come faster as things get worse.
            float dip = Mathf.PerlinNoise(Time.time * (5 + Danger * 9), 3.7f);
            float power = Danger < 0.05f || collapsed ? 1 : dip < 0.25f + Danger * 0.25f ? 0.25f : 1;
            towerMaterials.SetLamps(power); icyMaterials.SetLamps(power);
            RenderGuide();

            float railY = sim.TowerHeight + TowerSim.SwingClearance + 4.4f + (sim.HasActive ? railClear = sim.ActiveSpec.Height : railClear);
            bool show = !sim.GameOver;
            bool hanging = show && active && !sim.Dropping;
            trolley.gameObject.SetActive(show);
            beam.gameObject.SetActive(show);
            foreach (var t in slings) t.gameObject.SetActive(hanging);
            cable.gameObject.SetActive(show);
            hook.gameObject.SetActive(show);
            beam.localPosition = new Vector3(0, Mathf.Lerp(beam.localPosition.y, railY, 1 - Mathf.Exp(-6 * dt)), 0);

            Vector3 hookAt = new Vector3(hookX, beam.localPosition.y - 2.2f, 0);
            if (active)
            {
                active.Tick(Wind, dt);
                load.Tick(activePos.x, activeTilt, sim.Dropping, sim.WindOffset, sim.ActiveSpec.Weight, dt);
                var body = active.transform;
                float h = sim.ActiveSpec.Height, half = sim.ActiveWidth / 2 - 0.12f;
                body.localRotation = load.Rotation;
                // Swing about the lifting point, keeping the middle of the bay where the simulation says it is.
                var middle = Vector3.up * (h / 2);
                body.localPosition = activePos + middle - load.Rotation * middle;
                if (hanging)
                {
                    hookAt = body.TransformPoint(0, h + 1.7f, 0);
                    hookX = hookAt.x;
                    var eye = hookAt + Vector3.down * 0.75f;
                    for (int i = 0; i < 4; i++)
                        Stretch(slings[i], body.TransformPoint(i % 2 == 0 ? -half : half, h - 0.05f, i < 2 ? -0.92f : 0.92f), eye);
                }
            }
            trolley.localPosition = new Vector3(Mathf.Lerp(trolley.localPosition.x, hookAt.x * 0.93f, 1 - Mathf.Exp(-14 * dt)), beam.localPosition.y - .94f, 0);
            hook.localPosition = Vector3.Lerp(hook.localPosition, hookAt, hanging ? 1 : 1 - Mathf.Exp(-5 * dt));
            Stretch(cable, hook.localPosition, trolley.localPosition);

            if (preview) preview.transform.rotation = Quaternion.Euler(0, Mathf.Sin(Time.time * 0.9f) * 16, 0);   // never edge-on: its width must read true

            towerGlow = Mathf.Lerp(towerGlow, Mathf.Min(1, sim.Combo / 8f), 1 - Mathf.Exp(-5 * dt));
            var glow = Color.Lerp(Color.black, Brand.Orange * 0.55f, sim.Combo >= 2 ? towerGlow : towerGlow * 0.2f);
            towerMaterials.SetEmission(glow); icyMaterials.SetEmission(glow);
            loadMaterials.SetEmission(sim.AutoReady ? Brand.Magenta * (0.35f + 0.25f * Mathf.Sin(Time.time * 9))
                : sim.SlowMoTicks > 0 ? Brand.Cyan * 0.35f : Color.black);

            RenderMovers(dt);
        }

        void RenderGuide()
        {
            // The hardest modes leave you to judge it yourself.
            bool show = sim.HasActive && !sim.Dropping && !sim.GameOver && !sim.Condemned && !sim.Chaos;
            guide.gameObject.SetActive(show);
            if (!show) return;
            float half = sim.ActiveWidth / 2;
            guide.localPosition = new Vector3(sim.LandingX, sim.TowerHeight + 0.05f, -1.5f);
            guide.localRotation = Quaternion.Euler(0, 0, -sim.BendAngle(sim.TowerHeight));
            for (int i = 0; i < 2; i++)
            {
                guideMarks[i].transform.localPosition = new Vector3((i * 2 - 1) * (half - 0.05f), 0.2f, 0);
                guideMarks[i].transform.localScale = new Vector3(0.1f, 0.5f, 1);
            }
            guideMarks[2].transform.localPosition = Vector3.zero;
            guideMarks[2].transform.localScale = new Vector3(half * 2, 0.09f, 1);
        }

        static void Stretch(Transform line, Vector3 from, Vector3 to)
        {
            line.localPosition = from;
            line.localRotation = Quaternion.FromToRotation(Vector3.up, to - from);
            line.localScale = new Vector3(1, (to - from).magnitude, 1);
        }

        void RenderMovers(float dt)
        {
            seen.Clear();
            foreach (var p in sim.Projectiles)
            {
                seen.Add(p.Id);
                if (!movers.TryGetValue(p.Id, out var t)) movers[p.Id] = t = MakeProjectile();
                t.localPosition = new Vector3(p.X, p.Y, -1.4f);
                t.GetChild(1).localRotation = Quaternion.Euler(-22 + Mathf.Sin(p.Age * 0.05f) * 6, 0, -Mathf.Sign(p.Vx) * 5) * Quaternion.Euler(0, p.Age * 4f, 0);
                t.GetChild(0).localScale = Vector3.one * (5.2f + Mathf.Sin(p.Age * 0.1f) * 0.5f);
            }
            foreach (var p in sim.Pickups)
            {
                seen.Add(p.Id);
                if (!movers.TryGetValue(p.Id, out var t)) movers[p.Id] = t = MakePickup(p.Type);
                t.localPosition = new Vector3(p.X, p.Y, -1.4f);
                t.localScale = Vector3.one * (1 + Mathf.Sin(p.Life * 0.1f) * 0.06f);
                t.GetChild(1).localRotation = Quaternion.Euler(0, Mathf.Sin(p.Life * 0.04f) * 26, 0);
            }
            stale.Clear();
            foreach (var id in movers.Keys) if (!seen.Contains(id)) stale.Add(id);
            foreach (var id in stale) { Destroy(movers[id].gameObject); movers.Remove(id); }
        }

        static SpriteRenderer AddSprite(Transform parent, Sprite sprite, Color color, float size, int order)
        {
            var s = new GameObject(sprite.name).AddComponent<SpriteRenderer>();
            s.transform.SetParent(parent, false);
            s.transform.localScale = Vector3.one * size;
            s.sprite = sprite; s.color = color; s.sortingOrder = order;
            return s;
        }

        Transform MakeProjectile()
        {
            var t = new GameObject("Logo projectile").transform;
            t.SetParent(transform, false);
            AddSprite(t, Brand.Glow, Brand.Hazard.Alpha(0.7f), 5.2f, -1).transform.localPosition = Vector3.forward * 1.6f;
            ModelLibrary.Create("Props/LogoPyramid", t, movers3d).transform.localScale = Vector3.one * 2.4f;
            var tail = new GameObject("Trail").transform;
            tail.SetParent(t, false);
            tail.localPosition = Vector3.forward * 1.5f;   // behind the model, which would otherwise be sliced by it
            var trail = tail.gameObject.AddComponent<TrailRenderer>();
            trail.time = 0.55f;
            trail.widthCurve = AnimationCurve.Linear(0, 1.5f, 1, 0);
            trail.material = Resources.Load<Material>("Materials/Particle");
            trail.startColor = Brand.Orange.Alpha(0.7f);
            trail.endColor = Brand.Purple.Alpha(0);
            return t;
        }

        public static Color PickupColor(PowerupType t) =>
            t == PowerupType.Wide ? Brand.Hazard : t == PowerupType.SlowMo ? Brand.Cyan : t == PowerupType.Auto ? Brand.Magenta : Brand.Green;

        Transform MakePickup(PowerupType type)
        {
            var t = new GameObject("Pickup " + type).transform;
            t.SetParent(transform, false);
            var c = PickupColor(type);
            AddSprite(t, Brand.Glow, c.Alpha(0.8f), 4f, 1);
            var icon = ModelLibrary.Create("Props/Pickup_" + type, t, movers3d, new[] { c, c, c }).transform;
            icon.localScale = Vector3.one * 1.15f;
            return t;
        }
    }
}

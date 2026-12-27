using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace ClothFit
{
    public class ClothFitWindow : EditorWindow
    {
        [Serializable]
        class Entry
        {
            public SkinnedMeshRenderer renderer;
            public int role;
        }

        [Serializable]
        class SwayEntry
        {
            public Component component;     // PhysBone。ギミックや手動追加では null
            public Transform root;
            public bool manual;
            public bool enabled = true;
        }

        // role: 0=対象外 1=体 2以降=服（数字の小さい順に、内側から処理する）
        static readonly List<string> Roles = new List<string> { "対象外", "体", "服（内側）", "服（中間）", "服（外側）" };
        static readonly List<string> Outputs = new List<string> { "メッシュに焼き込む", "シェイプキーとして追加" };

        [SerializeField] GameObject avatar;
        [SerializeField] List<Entry> entries = new List<Entry>();
        [SerializeField] FitSettings settings = new FitSettings();
        [SerializeField] int output;
        [SerializeField] bool updateNormals = true;
        [SerializeField] List<Vector3> markers = new List<Vector3>();

        [SerializeField] List<SwayEntry> sways = new List<SwayEntry>();
        [SerializeField] float syncReach = 0.04f;
        [SerializeField] MotionSettings motion = new MotionSettings();

        VisualElement listArea, swayArea;
        HelpBox message;
        Material lineMaterial;

        [MenuItem("Tools/服の貫通修正 (ClothFit)")]
        static void Open()
        {
            var window = GetWindow<ClothFitWindow>("服の貫通修正");
            window.minSize = new Vector2(380, 640);
        }

        void OnEnable() { SceneView.duringSceneGui += DrawMarkers; }

        void OnDisable()
        {
            SceneView.duringSceneGui -= DrawMarkers;
            if (lineMaterial != null) DestroyImmediate(lineMaterial);
        }

        // ---- 画面 ----

        void CreateGUI()
        {
            var root = new ScrollView();
            root.style.paddingLeft = 8;
            root.style.paddingRight = 8;
            root.style.paddingTop = 8;
            rootVisualElement.Add(root);

            var avatarField = new ObjectField("アバター") { objectType = typeof(GameObject), allowSceneObjects = true, value = avatar };
            avatarField.RegisterValueChangedCallback(e => { avatar = e.newValue as GameObject; Rescan(false); });
            root.Add(avatarField);
            root.Add(new Button(() => Rescan(true)) { text = "メッシュ一覧を更新" });

            listArea = new VisualElement();
            listArea.style.marginTop = 6;
            listArea.style.marginBottom = 6;
            root.Add(listArea);

            AddLength(root, "体との隙間 (mm)", "体の表面から服をどれだけ浮かせるか。動いたときに貫通するなら増やします。", 0f, 10f,
                () => settings.margin, v => settings.margin = v);
            AddLength(root, "直す深さの上限 (mm)", "これより深く埋まった部分は触りません。直らない箇所が残るなら増やします。", 5f, 100f,
                () => settings.maxDepth, v => settings.maxDepth = v);
            AddLength(root, "なじませる範囲 (mm)", "押し出しを周囲へ広げる距離。でこぼこが気になるなら増やします。", 0f, 100f,
                () => settings.falloff, v => settings.falloff = v);
            AddLength(root, "形を保つ小物の大きさ (mm)", "これより小さい独立パーツ（ボタンなど）は、変形させずに平行移動します。", 0f, 100f,
                () => settings.rigidSize, v => settings.rigidSize = v);

            var smooth = new SliderInt("滑らかさ", 0, 20) { value = settings.smoothing, showInputField = true };
            smooth.RegisterValueChangedCallback(e => settings.smoothing = e.newValue);
            root.Add(smooth);

            var outputField = new DropdownField("結果の保存方法", Outputs, output);
            outputField.tooltip = "シェイプキーにすると、効き具合を後から0〜100で調整できます。";
            outputField.RegisterValueChangedCallback(e => output = Outputs.IndexOf(e.newValue));
            root.Add(outputField);

            var normalToggle = new Toggle("陰影も合わせて更新") { value = updateNormals };
            normalToggle.RegisterValueChangedCallback(e => updateNormals = e.newValue);
            root.Add(normalToggle);

            var inspect = new Button(() => Run(true)) { text = "貫通を検査（変更なし）" };
            inspect.style.marginTop = 10;
            root.Add(inspect);
            var fit = new Button(() => Run(false)) { text = "今のポーズの貫通だけを直す" };
            fit.style.height = 32;
            root.Add(fit);
            root.Add(new Button(Restore) { text = "服を元のメッシュに戻す" });

            var syncTitle = new Label("揺れ（PhysBone・ギミック）の同期");
            syncTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            syncTitle.style.marginTop = 14;
            root.Add(syncTitle);
            root.Add(new Label("服も一緒に動かす、体の揺れボーン"));
            swayArea = new VisualElement();
            root.Add(swayArea);
            var addBone = new ObjectField("ボーンを手動で追加") { objectType = typeof(Transform), allowSceneObjects = true };
            addBone.tooltip = "一覧に出ないギミックは、体を動かしているボーンをHierarchyからここへ入れてください。";
            addBone.RegisterValueChangedCallback(e =>
            {
                var bone = e.newValue as Transform;
                if (bone == null) return;
                addBone.SetValueWithoutNotify(null);
                AddManual(bone);
            });
            root.Add(addBone);
            AddLength(root, "同期させる距離 (mm)", "体からこの距離までの服を一緒に揺らします。離れるほど弱くなります。", 10f, 150f,
                () => syncReach, v => syncReach = v);
            AddSlider(root, "揺れの大きさ (度)", "想定する揺れの角度。大きく揺れる設定なら増やします。", 5f, 60f,
                () => motion.angle, v => motion.angle = v);
            AddSlider(root, "つぶれ・伸び (%)", "想定するつぶれと伸びの強さ。ましゅまろPBで深くつぶすなら増やします。", 0f, 70f,
                () => motion.squish * 100f, v => motion.squish = v / 100f);
            AddLength(root, "動き対策で広げる上限 (mm)", "動いたときの貫通が残るなら増やします。増やすほど服がふくらみます。", 0f, 50f,
                () => motion.maxExpand, v => motion.maxExpand = v);
            var motionFit = new Button(FitMotion) { text = "動いても貫通しないように直す（おすすめ）" };
            motionFit.style.height = 40;
            motionFit.style.marginTop = 6;
            root.Add(motionFit);
            root.Add(new Button(Sync) { text = "揺れの同期だけ行う（服の形は変えない）" });

            message = new HelpBox("アバターを指定し、一覧で「体」と「服」を選んでください。", HelpBoxMessageType.Info);
            root.Add(message);

            RebuildList();
            RebuildSways();
        }

        static void AddLength(VisualElement parent, string label, string tip, float min, float max, Func<float> get, Action<float> set)
        {
            AddSlider(parent, label, tip, min, max, () => get() * 1000f, v => set(v / 1000f));
        }

        static void AddSlider(VisualElement parent, string label, string tip, float min, float max, Func<float> get, Action<float> set)
        {
            var slider = new Slider(label, min, max) { value = get(), showInputField = true, tooltip = tip };
            slider.RegisterValueChangedCallback(e => set(e.newValue));
            parent.Add(slider);
        }

        void Rescan(bool keepRoles)
        {
            var old = new Dictionary<SkinnedMeshRenderer, int>();
            if (keepRoles)
                foreach (Entry e in entries)
                    if (e.renderer != null) old[e.renderer] = e.role;
            entries.Clear();
            markers.Clear();
            SceneView.RepaintAll();
            if (avatar != null)
                foreach (SkinnedMeshRenderer r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (r.sharedMesh == null) continue;
                    int role;
                    if (!old.TryGetValue(r, out role)) role = r.gameObject.activeInHierarchy && LooksLikeBody(r.name) ? 1 : 0;
                    entries.Add(new Entry { renderer = r, role = role });
                }
            RebuildList();
            RebuildSways();
        }

        /// <summary>体のウェイトに使われているボーンを動かすものだけを一覧にする（髪などは出さない）。</summary>
        void RebuildSways()
        {
            if (swayArea == null) return;
            swayArea.Clear();
            List<SwayEntry> old = sways;
            sways = new List<SwayEntry>();
            if (avatar != null)
            {
                HashSet<Transform> used = UsedBodyBones();
                var covered = new HashSet<Transform>();
                foreach (PhysBoneFinder.Chain chain in PhysBoneFinder.Find(avatar))
                {
                    if (!chain.bones.Overlaps(used)) continue;
                    covered.UnionWith(chain.bones);
                    AddSway(old, chain.component, chain.root, false, "PhysBone");
                }
                foreach (SwayEntry m in old.Where(e => e.manual && e.root != null && e.root.IsChildOf(avatar.transform)))
                {
                    covered.UnionWith(PhysBoneFinder.WithDescendants(m.root));
                    AddSway(old, null, m.root, true, "手動");
                }
                foreach (Transform t in PhysBoneFinder.FindSoftBodyRoots(used))
                    if (!covered.Contains(t)) AddSway(old, null, t, false, "ギミック用");
            }
            if (sways.Count == 0) swayArea.Add(new Label("（見つかりません。一覧で「体」を選ぶか、下の欄で追加してください）"));
        }

        void AddSway(List<SwayEntry> old, Component component, Transform root, bool manual, string kind)
        {
            SwayEntry previous = old.FirstOrDefault(e => e.component == component && e.root == root);
            var entry = new SwayEntry { component = component, root = root, manual = manual, enabled = previous == null || previous.enabled };
            sways.Add(entry);
            var toggle = new Toggle(root.name + "（" + kind + "）") { value = entry.enabled };
            toggle.RegisterValueChangedCallback(c => entry.enabled = c.newValue);
            swayArea.Add(toggle);
        }

        void AddManual(Transform bone)
        {
            if (avatar == null || !bone.IsChildOf(avatar.transform))
                Show("アバターの中にあるボーンを入れてください。", HelpBoxMessageType.Warning);
            else if (!PhysBoneFinder.WithDescendants(bone).Overlaps(UsedBodyBones()))
                Show("「" + bone.name + "」は体のメッシュを動かしていません。ギミックの部品ではなく、体側のボーンを入れてください。", HelpBoxMessageType.Warning);
            else if (!sways.Any(e => e.root == bone))
            {
                sways.Add(new SwayEntry { root = bone, manual = true });
                RebuildSways();
            }
        }

        HashSet<Transform> UsedBodyBones()
        {
            var used = new HashSet<Transform>();
            foreach (Entry e in entries)
                if (e.role == 1 && e.renderer != null && e.renderer.sharedMesh != null) CollectUsedBones(e.renderer, used);
            return used;
        }

        static void CollectUsedBones(SkinnedMeshRenderer renderer, HashSet<Transform> used)
        {
            Transform[] bones = renderer.bones;
            var indices = new HashSet<int>();
            foreach (BoneWeight w in renderer.sharedMesh.boneWeights)
            {
                if (w.weight0 > 0f) indices.Add(w.boneIndex0);
                if (w.weight1 > 0f) indices.Add(w.boneIndex1);
                if (w.weight2 > 0f) indices.Add(w.boneIndex2);
                if (w.weight3 > 0f) indices.Add(w.boneIndex3);
            }
            foreach (int i in indices)
                if (i < bones.Length && bones[i] != null) used.Add(bones[i]);
        }

        static bool LooksLikeBody(string name)
        {
            string n = name.ToLowerInvariant();
            return (n.Contains("body") && !n.Contains("bodysuit")) || n.Contains("skin") || n.Contains("素体");
        }

        void RebuildList()
        {
            if (listArea == null) return;
            listArea.Clear();
            foreach (Entry entry in entries)
            {
                if (entry.renderer == null) continue;
                Entry e = entry;
                bool active = e.renderer.gameObject.activeInHierarchy;
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                var name = new Button(() => EditorGUIUtility.PingObject(e.renderer)) { text = e.renderer.name + (active ? "" : "（非表示）") };
                name.style.flexGrow = 1;
                name.style.flexShrink = 1;
                name.style.flexBasis = 0;
                name.style.unityTextAlign = TextAnchor.MiddleLeft;
                var role = new DropdownField(Roles, e.role);
                role.style.width = 110;
                role.RegisterValueChangedCallback(c =>
                {
                    e.role = Roles.IndexOf(c.newValue);
                    RebuildSways();
                });
                row.Add(name);
                row.Add(role);
                listArea.Add(row);
            }
        }

        void Show(string text, HelpBoxMessageType type)
        {
            message.text = text;
            message.messageType = type;
        }

        // ---- 実行 ----

        bool Prepare(out List<Entry> bodies, out List<Entry> clothes)
        {
            entries.RemoveAll(e => e.renderer == null || e.renderer.sharedMesh == null);
            bodies = entries.Where(e => e.role == 1).ToList();
            clothes = entries.Where(e => e.role >= 2).OrderBy(e => e.role).ToList();
            string problem = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode) problem = "再生モードを止めてから実行してください。";
            else if (avatar != null && EditorUtility.IsPersistent(avatar)) problem = "プレハブではなく、シーンに置いたアバターを指定してください。";
            else if (bodies.Count == 0 || clothes.Count == 0) problem = "「体」と「服」を最低1つずつ選んでください。";
            if (problem != null) Show(problem, HelpBoxMessageType.Warning);
            return problem == null;
        }

        void Run(bool inspectOnly)
        {
            List<Entry> bodies, clothes;
            if (!Prepare(out bodies, out clothes)) return;

            var pending = new List<PendingMesh>();
            try
            {
                var points = new List<Vector3>();
                string report = Process(bodies, clothes, inspectOnly, pending, points);
                if (report == null) { Show("中断しました。何も変更していません。", HelpBoxMessageType.Info); return; }
                // 全部の計算が成功してから、まとめて反映する
                Apply(pending);
                markers = points;
                Show(report, points.Count == 0 ? HelpBoxMessageType.Info : HelpBoxMessageType.Warning);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Show("エラー: " + ex.Message, HelpBoxMessageType.Error);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                SceneView.RepaintAll();
            }
        }

        class PendingMesh
        {
            public SkinnedMeshRenderer renderer;
            public Mesh source;
            public Vector3[] delta;
            public Transform[] bones;      // null = ボーンは変更しない
            public Mesh temporary;         // 保存後に捨てる途中のメッシュ
        }

        string Process(List<Entry> bodies, List<Entry> clothes, bool inspectOnly, List<PendingMesh> pending, List<Vector3> points)
        {
            const string title = "服の貫通修正";
            EditorUtility.DisplayProgressBar(title, "体を読み取り中", 0f);
            var bodyVerts = new List<Vector3>();
            var bodyTris = new List<int>();
            foreach (Entry b in bodies)
            {
                SkinnedSnapshot s = SkinnedSnapshot.Capture(b.renderer);
                int offset = bodyVerts.Count;
                bodyVerts.AddRange(s.world);
                bodyTris.AddRange(s.triangles.Select(t => t + offset));
            }
            var body = new BodySurface(bodyVerts.ToArray(), bodyTris.ToArray());

            var lines = new List<string>();
            // 同じ層の服どうしは互いに押し合わず、次の層の下地になる
            var layer = new List<KeyValuePair<Vector3[], int[]>>();
            for (int i = 0; i < clothes.Count; i++)
            {
                if (i > 0 && clothes[i].role != clothes[i - 1].role)
                {
                    foreach (var c in layer) body = body.WithClothing(c.Key, c.Value);
                    layer.Clear();
                }
                SkinnedMeshRenderer r = clothes[i].renderer;
                int index = i;
                SkinnedSnapshot snap = SkinnedSnapshot.Capture(r);
                var solver = new ClothFitSolver(snap.world, snap.triangles, body, settings);
                FitResult result = solver.Solve(inspectOnly, p =>
                    EditorUtility.DisplayCancelableProgressBar(title, r.name, (index + p) / clothes.Count));
                if (result == null) return null;

                if (inspectOnly)
                    lines.Add(r.name + ": 貫通 " + result.penetratingBefore + " か所");
                else
                {
                    lines.Add(r.name + ": 貫通 " + result.penetratingBefore + " → " + result.penetratingAfter
                              + " か所（最大移動 " + (result.maxMove * 1000f).ToString("0.0") + " mm）");
                    if (result.maxMove > 0f)
                        pending.Add(new PendingMesh { renderer = r, source = r.sharedMesh, delta = snap.ToMeshSpace(result.displacement) });
                }
                points.AddRange(result.pointsAfter);
                var fitted = new Vector3[snap.world.Length];
                for (int v = 0; v < fitted.Length; v++) fitted[v] = snap.world[v] + result.displacement[v];
                layer.Add(new KeyValuePair<Vector3[], int[]>(fitted, snap.triangles));
            }
            string text = string.Join("\n", lines);
            if (points.Count > 0) text += "\nシーンビューの赤い印が貫通している場所です。";
            return text;
        }

        void Apply(List<PendingMesh> pending)
        {
            if (pending.Count == 0) return;
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("服の貫通修正");
            int group = Undo.GetCurrentGroup();
            foreach (PendingMesh p in pending)
            {
                string shape;
                Mesh mesh = MeshWriter.Create(p.source, p.delta, output == 1, updateNormals, out shape);
                MeshWriter.Save(mesh, p.renderer.sharedMesh);
                Undo.RecordObject(p.renderer, "服の貫通修正");
                if (p.bones != null) p.renderer.bones = p.bones;
                p.renderer.sharedMesh = mesh;
                if (shape != null) p.renderer.SetBlendShapeWeight(mesh.GetBlendShapeIndex(shape), 100f);
                PrefabUtility.RecordPrefabInstancePropertyModifications(p.renderer);
            }
            Undo.CollapseUndoOperations(group);
            AssetDatabase.SaveAssets();
        }

        bool CollectSways(out HashSet<Transform> synced, out HashSet<Transform> all)
        {
            synced = new HashSet<Transform>();
            all = new HashSet<Transform>();
            if (avatar != null)
                foreach (PhysBoneFinder.Chain chain in PhysBoneFinder.Find(avatar))
                {
                    all.UnionWith(chain.bones);
                    if (sways.Any(e => e.enabled && e.component == chain.component)) synced.UnionWith(chain.bones);
                }
            foreach (SwayEntry e in sways)
                if (e.enabled && e.component == null && e.root != null) synced.UnionWith(PhysBoneFinder.WithDescendants(e.root));
            if (synced.Count == 0) Show("同期する揺れボーンを1つ以上選んでください。", HelpBoxMessageType.Warning);
            return synced.Count > 0;
        }

        /// <summary>揺れの同期、静止時の修正、動いたときの修正をまとめて行う。</summary>
        void FitMotion()
        {
            const string title = "動いても貫通しないように直す";
            List<Entry> bodies, clothes;
            if (!Prepare(out bodies, out clothes)) return;
            var pending = new List<PendingMesh>();
            try
            {
                HashSet<Transform> synced, all;
                if (!CollectSways(out synced, out all)) return;
                EditorUtility.DisplayProgressBar(title, "体の動きを計算中", 0f);
                List<SkinnedMeshRenderer> bodyRenderers = bodies.Select(b => b.renderer).ToList();
                var sync = new PhysBoneSync(bodyRenderers, synced, all);
                var fitter = new MotionFitter(bodyRenderers, synced, settings, motion);

                var lines = new List<string>();
                var points = new List<Vector3>();
                bool left = false;
                var layer = new List<PendingMesh>();
                for (int i = 0; i < clothes.Count; i++)
                {
                    if (i > 0 && clothes[i].role != clothes[i - 1].role)
                    {
                        foreach (PendingMesh l in layer) fitter.AddLayer(l.renderer, l.source, l.bones ?? l.renderer.bones, l.delta);
                        layer.Clear();
                    }
                    SkinnedMeshRenderer r = clothes[i].renderer;
                    int index = i;
                    PhysBoneSync.Result s = sync.Apply(r, syncReach, settings.rigidSize);
                    var p = new PendingMesh { renderer = r, source = s.mesh ?? r.sharedMesh, bones = s.bones, temporary = s.mesh };
                    pending.Add(p);
                    MotionFitter.Result result = fitter.Fit(r, p.source, p.bones ?? r.bones, f =>
                        EditorUtility.DisplayCancelableProgressBar(title, r.name, (index + f) / clothes.Count));
                    if (result == null) { Show("中断しました。何も変更していません。", HelpBoxMessageType.Info); return; }
                    p.delta = result.delta;
                    layer.Add(p);
                    points.AddRange(result.restPoints);
                    left |= result.motionAfter > 0 || result.restAfter > 0;

                    string line = r.name + ": 静止時の貫通 " + result.restBefore + " → " + result.restAfter
                                + " か所 / 動き" + fitter.PoseCount + "姿勢の合計 " + result.motionBefore + " → " + result.motionAfter
                                + " か所（最大移動 " + (result.maxMove * 1000f).ToString("0.0") + " mm）";
                    if (result.motionAfter > 0) line += "\n　最も残っている動き: " + result.worstPose;
                    lines.Add(line);
                }
                Apply(pending.Where(p => p.temporary != null || p.delta.Any(d => d != Vector3.zero)).ToList());
                markers = points;
                if (left) lines.Add("残っている場合は「動き対策で広げる上限」か「体との隙間」を増やし、元のメッシュに戻してからやり直してください。");
                Show(string.Join("\n", lines), left ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Show("エラー: " + ex.Message, HelpBoxMessageType.Error);
            }
            finally
            {
                foreach (PendingMesh p in pending)
                    if (p.temporary != null) DestroyImmediate(p.temporary);
                EditorUtility.ClearProgressBar();
                SceneView.RepaintAll();
            }
        }

        void Sync()
        {
            List<Entry> bodies, clothes;
            if (!Prepare(out bodies, out clothes)) return;
            try
            {
                HashSet<Transform> synced, all;
                if (!CollectSways(out synced, out all)) return;

                EditorUtility.DisplayProgressBar("揺れの同期", "体を読み取り中", 0f);
                var sync = new PhysBoneSync(bodies.Select(b => b.renderer), synced, all);
                var done = new List<KeyValuePair<SkinnedMeshRenderer, PhysBoneSync.Result>>();
                var lines = new List<string>();
                for (int i = 0; i < clothes.Count; i++)
                {
                    SkinnedMeshRenderer r = clothes[i].renderer;
                    EditorUtility.DisplayProgressBar("揺れの同期", r.name, (float)i / clothes.Count);
                    PhysBoneSync.Result result = sync.Apply(r, syncReach, settings.rigidSize);
                    if (result.mesh == null) { lines.Add(r.name + ": 揺れる部分の近くに服がないため、変更なし"); continue; }
                    string line = r.name + ": " + result.changedVertices + " 頂点を同期しました";
                    if (result.replacedBones.Count > 0)
                        line += "\n　服側のボーン（" + string.Join(", ", result.replacedBones) + "）は体のボーンに置き換えました。";
                    lines.Add(line);
                    done.Add(new KeyValuePair<SkinnedMeshRenderer, PhysBoneSync.Result>(r, result));
                }

                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("揺れの同期");
                int group = Undo.GetCurrentGroup();
                foreach (var d in done)
                {
                    MeshWriter.Save(d.Value.mesh, d.Key.sharedMesh);
                    Undo.RecordObject(d.Key, "揺れの同期");
                    d.Key.bones = d.Value.bones;
                    d.Key.sharedMesh = d.Value.mesh;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(d.Key);
                }
                Undo.CollapseUndoOperations(group);
                AssetDatabase.SaveAssets();
                Show(string.Join("\n", lines), HelpBoxMessageType.Info);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Show("エラー: " + ex.Message, HelpBoxMessageType.Error);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                SceneView.RepaintAll();
            }
        }

        void Restore()
        {
            int restored = 0;
            foreach (Entry e in entries)
            {
                if (e.role < 2 || e.renderer == null) continue;
                Mesh original = MeshWriter.FindOriginal(e.renderer.sharedMesh);
                if (original == null) continue;
                Undo.RecordObject(e.renderer, "服を元のメッシュに戻す");
                // 同期で追加したボーンは末尾にあるので、元の本数に戻せば元どおりになる
                Transform[] bones = e.renderer.bones;
                int boneCount = original.bindposes.Length;
                if (bones.Length > boneCount) e.renderer.bones = bones.Take(boneCount).ToArray();
                e.renderer.sharedMesh = original;
                PrefabUtility.RecordPrefabInstancePropertyModifications(e.renderer);
                restored++;
            }
            markers.Clear();
            SceneView.RepaintAll();
            Show(restored > 0 ? restored + " 着を元のメッシュに戻しました。" : "一覧で「服」にしたものの中に、このツールで変形した服はありません。", HelpBoxMessageType.Info);
        }

        // ---- シーン表示 ----

        void DrawMarkers(SceneView view)
        {
            if (markers.Count == 0 || Event.current.type != EventType.Repaint) return;
            if (lineMaterial == null)
            {
                lineMaterial = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
                lineMaterial.SetInt("_ZTest", (int)CompareFunction.Always);
                lineMaterial.SetInt("_ZWrite", 0);
            }
            lineMaterial.SetPass(0);
            Vector3 right = view.camera.transform.right * 0.0015f, up = view.camera.transform.up * 0.0015f;
            GL.Begin(GL.LINES);
            GL.Color(Color.red);
            foreach (Vector3 p in markers)
            {
                GL.Vertex(p - right - up); GL.Vertex(p + right + up);
                GL.Vertex(p - right + up); GL.Vertex(p + right - up);
            }
            GL.End();
        }
    }
}

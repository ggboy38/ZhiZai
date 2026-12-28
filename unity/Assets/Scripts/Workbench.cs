using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace ZhiZai
{
    public sealed class Workbench : MonoBehaviour
    {
        private readonly Dictionary<string, GameObject> cargo = new Dictionary<string, GameObject>();
        private Transform model;
        private TextMesh panel;
        private Replay replay;
        private PlanSnapshot snapshot;
        private Material steel, floor, accent, ink, amber, teal, glass;
        private Material[] palette;
        private Font font;
        private string server = "http://127.0.0.1:8765";
        private string planId = "";
        private string source = "";
        private string status = "";
        private bool loading;
        private bool smoke, dockLink;
        private string screenshot;
        private Rig rig;

        [Serializable] private sealed class LinkSettings
        {
            public string url, id, mode;
        }

        private void Awake()
        {
            Application.targetFrameRate = 72;
            var args = Environment.GetCommandLineArgs();
            smoke = Array.IndexOf(args, "-zhizai-smoke") >= 0;
            server = Argument(args, "-zhizai-api", server);
            planId = Argument(args, "-zhizai-plan", "");
            screenshot = Argument(args, "-zhizai-screenshot", "");
            if (Array.IndexOf(args, "-robot-smoke") >= 0) smoke = true;
            var config = Resources.Load<TextAsset>("ServiceEndpoint");
            if (config && Array.IndexOf(args, "-zhizai-api") < 0) server = config.text.Trim();
#if UNITY_ANDROID && DEVELOPMENT_BUILD && !UNITY_EDITOR
            // One-shot USB regression fixture. Never treat a downloaded customer link as a test.
            var testFile=Path.Combine(Application.persistentDataPath,"zhizai-dock-check.json");
            if(File.Exists(testFile))
            {
                var job=JsonUtility.FromJson<LinkSettings>(File.ReadAllText(testFile));
                File.Delete(testFile);
                if(job?.mode!="dock-check" || !Uri.TryCreate(job.url,UriKind.Absolute,out var host) ||
                    host.Scheme!="http" || host.Host!="127.0.0.1" || host.UserInfo!="" ||
                    string.IsNullOrEmpty(job.id) || !Regex.IsMatch(job.id,"^[0-9a-f]{64}$"))
                    throw new InvalidDataException("Invalid USB test job");
                gameObject.SetActive(false);
                new GameObject("Dock check").AddComponent<Robotics.PortalRunner>().OpenDock(this,job.url,job.id,true);
                return;
            }
#endif
            if (Application.platform == RuntimePlatform.Android) ReadHeadsetLink();
            var dock=Argument(args,"-dock","");
            if(Application.platform==RuntimePlatform.Android && (dockLink || planId.Length==0))
                dock=dockLink?planId:"practice";
            var gantry=Argument(args,"-gantry","");
            if(gantry.Length>0 && Application.platform!=RuntimePlatform.Android)
            {
                gameObject.SetActive(false);
                new GameObject("Loading Bay").AddComponent<Robotics.PortalRunner>().Bind(
                    server.Trim(),gantry,Array.IndexOf(args,"-gantry-check")>=0);
                return;
            }
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            steel = Surface("344D64"); floor = Surface("233A4D"); accent = Surface("53D5BE");
            ink = Surface("D9E7F1"); amber = Surface("FFA945"); teal = Surface("124C58");
            glass = Surface("142A3C");
            palette = new[] { Surface("087B79"), Surface("BC5929"), Surface("3D64A4"),
                Surface("80569E"), Surface("647837") };
            CreateRoom();
            rig = gameObject.AddComponent<Rig>();
            rig.Bind(this);
            LoadSample();
            if(dock.Length>0){OpenDock(dock);return;}
            if (Array.IndexOf(args,"-robot")>=0 || Array.IndexOf(args,"-robot-smoke")>=0)
            {
                OpenRobot();
                return;
            }
            if (!string.IsNullOrEmpty(planId)) StartCoroutine(Fetch());
            else if (smoke) FailSmoke("Missing -zhizai-plan");
        }

        private static string Argument(string[] args, string key, string fallback)
        {
            int index = Array.IndexOf(args, key);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
        }

        private void CreateRoom()
        {
            RenderSettings.ambientLight = new Color(.78f, .8f, .83f);
            var light = new GameObject("Ceiling light", typeof(Light)).GetComponent<Light>();
            light.transform.SetParent(transform,false);
            light.type = LightType.Directional;
            light.intensity = 1.25f;
            light.transform.rotation = Quaternion.Euler(46, -30, 0);

            Block("Dock", new Vector3(0, -.06f, 2), new Vector3(12, .1f, 11), glass, transform);
            Block("Bench", new Vector3(0, .77f, 2.65f), new Vector3(2.7f, .17f, 2.15f), steel, transform);
            Block("Bench support", new Vector3(0, .4f, 2.7f), new Vector3(1.7f, .79f, 1.12f), floor, transform);
            Label("ZHIZAI / LOAD REHEARSAL", new Vector3(-1.27f, 2.28f, 3.53f), .082f, ink, transform);

            Block("Task board", new Vector3(0, 1.85f, 3.6f), new Vector3(2.65f, .64f, .04f), floor, transform);
            panel = Label("", new Vector3(-1.22f, 2.09f, 3.57f), .074f, ink, transform);
            DockButton("R6 TEACH",-.81f,()=>OpenDock("practice"));
            DockButton("FLEET 500",0,()=>OpenDock("fleet"));
            if(Application.platform==RuntimePlatform.Android)DockButton("WEB DOCK",.81f,ReloadDock);
            AddButton("PREV", 0, () => Move(-1));
            AddButton("NEXT", 1, () => Move(1));
            AddButton("NEXT STOP", 2, GoToStop);
            AddButton("RESET", 3, () => Seek(0));
            AddButton("RELOAD", 4, ReloadPlan);
            var robot=Block("ROBOT LAB",new Vector3(.90f,2.31f,3.56f),
                new Vector3(.70f,.15f,.06f),teal,transform,true);
            robot.AddComponent<WorldButton>().Action=OpenLab;
            var test=Block("BENCH TEST",new Vector3(1.11f,1.15f,2.33f),
                new Vector3(.57f,.14f,.07f),teal,transform,true);
            test.AddComponent<WorldButton>().Action=OpenRobot;
            Label("BENCH TEST",new Vector3(.88f,1.195f,2.29f),.052f,ink,test.transform,false);
            Label("ROBOT LAB",new Vector3(.66f,2.36f,3.52f),.062f,ink,transform);
        }

        private void DockButton(string caption,float x,Action action)
        {
            var b=Block(caption,new Vector3(x,1.37f,1.75f),new Vector3(.64f,.14f,.07f),teal,transform,true);
            b.AddComponent<WorldButton>().Action=action;
            Label(caption,new Vector3(x-.23f,1.416f,1.708f),.051f,ink,b.transform,false);
        }

        private void OpenLab()
        {
            if(loading)return;
            if(Application.platform==RuntimePlatform.Android)
            {
                dockLink=false;
                ReadHeadsetLink();
            }
            string order=dockLink || (Application.platform!=RuntimePlatform.Android && planId.Trim().Length>0)
                ?planId.Trim():"practice";
            gameObject.SetActive(false);
            new GameObject("Order Robot Lab").AddComponent<Robotics.PortalRunner>().OpenDock(this,server.Trim(),order,false,true);
        }

        internal void OpenDock(string id)
        {
            if(loading)return;
            gameObject.SetActive(false);
            new GameObject("R6 Dock").AddComponent<Robotics.PortalRunner>().OpenDock(this,server.Trim(),id);
        }

        private void OpenRobot()
        {
            if (loading) return;
            gameObject.SetActive(false);
            new GameObject("Robot Lab").AddComponent<Robotics.RobotLab>().Bind(
                this,server.Trim(),planId.Trim(),screenshot);
        }

        private void AddButton(string name, int index, Action action)
        {
            float x = -1.08f + .54f * index;
            var button = Block(name, new Vector3(x, 1.03f, 1.56f),
                new Vector3(.45f, .14f, .085f), teal, transform, true);
            button.AddComponent<WorldButton>().Action = action;
            Label(name, new Vector3(x - .183f, 1.065f, 1.507f), .037f, ink, button.transform, false);
        }

        private Material Surface(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out var color);
            var mat = new Material(Resources.Load<Material>("Solid"));
            mat.color = color;
            return mat;
        }

        private GameObject Block(string label, Vector3 center, Vector3 size, Material color,
            Transform parent, bool hit = false)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = label;
            cube.transform.SetParent(parent, false);
            cube.transform.localPosition = center;
            cube.transform.localScale = size;
            cube.GetComponent<Renderer>().sharedMaterial = color;
            if (!hit) Destroy(cube.GetComponent<Collider>());
            return cube;
        }

        private TextMesh Label(string label, Vector3 position, float unit, Material color,
            Transform parent, bool local = true)
        {
            var item = new GameObject("Label", typeof(TextMesh));
            item.transform.SetParent(parent, false);
            if (local) item.transform.localPosition = position;
            else
            {
                item.transform.position = position;
                item.transform.localScale = new Vector3(1 / parent.localScale.x,
                    1 / parent.localScale.y, 1 / parent.localScale.z);
            }
            var text = item.GetComponent<TextMesh>();
            text.font = font;
            text.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            text.anchor = TextAnchor.UpperLeft;
            text.fontSize = 48;
            text.characterSize = unit * 0.2f;
            text.color = color.color;
            text.text = label;
            return text;
        }

        private void Show(PlanSnapshot data, string origin)
        {
            var trace = new Replay(data);
            if (model)
            {
                model.gameObject.SetActive(false);
                Destroy(model.gameObject);
            }
            snapshot = data;
            replay = trace;
            source = origin;
            cargo.Clear();
            model = new GameObject("Trailer").transform;
            model.SetParent(transform, false);
            BuildTrailer(data);
            Seek(0);
        }

        private void BuildTrailer(PlanSnapshot data)
        {
            PlanOrder order = data.order;
            float scale = 1.78f / Mathf.Max(order.length, order.width);
            float depth = order.length * scale;
            float width = order.width * scale;
            float laneWidth = width / order.lanes;
            float tail = 2.64f - depth / 2f;
            float front = tail + depth;
            const float deck = .898f;
            Block("Trailer deck", new Vector3(0, deck-.016f, 2.64f),
                new Vector3(width+.04f, .032f, depth+.04f), floor, model);
            Block("Rear threshold", new Vector3(0, deck+.008f, tail),
                new Vector3(width+.06f, .016f, .045f), accent, model);
            Block("Front wall", new Vector3(0, deck+.085f, front),
                new Vector3(width+.04f, .17f, .028f), steel, model);
            for (int i = 0; i <= order.lanes; i++)
            {
                float edge = -width / 2 + laneWidth * i;
                Block("Lane line", new Vector3(edge, deck+.009f, 2.64f),
                    new Vector3(.012f, .013f, depth), steel, model);
            }
            Label("TAIL", new Vector3(-width/2, deck+.07f, tail-.049f), .037f, accent, model);

            foreach (PlanBox box in data.plan.boxes)
            {
                var group = new GameObject("Box " + box.code);
                group.transform.SetParent(model, false);
                var dimensions = new Vector3(box.width, box.height, box.length) * scale;
                float x = -width / 2 + laneWidth * (box.lane - .5f);
                float z = front - (box.x + box.length / 2f) * scale;
                var center = new Vector3(x, deck + dimensions.y / 2f, z);
                // Leave a visual seam between adjacent boxes. Coordinates remain the API coordinates.
                Block(box.code, center, Vector3.Max(dimensions - Vector3.one * .009f,
                    Vector3.one * .002f), palette[(box.stop - 1) % palette.Length], group.transform);
                var top = new Vector3(x, deck + dimensions.y + .015f, z);
                var boxLabel = Label(box.code, top, Mathf.Min(.09f, dimensions.x / (box.code.Length + 1)),
                    ink, group.transform);
                boxLabel.anchor = TextAnchor.MiddleCenter;
                boxLabel.transform.localRotation = Quaternion.Euler(90, 0, 0);
                var highlighted = Block("Next event highlight", center + new Vector3(0, dimensions.y / 2, 0),
                    new Vector3(dimensions.x, .01f, dimensions.z), amber, group.transform);
                highlighted.SetActive(false);
                cargo.Add(box.code, group);
            }
        }

        public void Move(int delta)
        {
            if (replay != null) Seek(replay.Step + delta);
        }

        public void GoToStop()
        {
            if (replay == null) return;
            replay.NextStop();
            Seek(replay.Step);
        }

        private void Seek(int step)
        {
            replay.SetStep(step);
            foreach (var pair in cargo)
            {
                pair.Value.SetActive(replay.Contains(pair.Key));
                pair.Value.transform.Find("Next event highlight").gameObject
                    .SetActive(pair.Key == replay.Next?.code);
            }
            panel.text = Subtitle();
        }

        private string Subtitle()
        {
            var action = replay.Current;
            string route = action == null ? "START  |  ALL BOXES IN TRAILER" :
                $"STOP {action.stop}   LANE {action.lane}   {ActionName(action.action)} {action.code}";
            string next = replay.Next == null ? "COMPLETE" :
                $"NEXT  {ActionName(replay.Next.action)} {replay.Next.code}";
            return $"{source}  /  {replay.Step} OF {replay.Count}\n{route}\n{next}\n" +
                $"FILL {snapshot.plan.utilization:0.#}%   MOVES {snapshot.plan.moves}   OFFSET {snapshot.plan.offset:0.#} CM" +
                (string.IsNullOrEmpty(status) ? "" : "\n" + status);
        }

        private static string ActionName(string action) => action == "暂移" ? "MOVE ASIDE" :
            action == "放回" ? "RESTORE" : "UNLOAD";

        private void LoadSample()
        {
            var resource = Resources.Load<TextAsset>("SixBox");
            Show(PlanSnapshot.Parse(resource.text), "OFFLINE SAMPLE");
            status = "";
            Seek(0);
        }

        private void ReadHeadsetLink()
        {
            string path = Path.Combine(Application.persistentDataPath, "zhizai-link.json");
            if (!File.Exists(path)) return;
            try
            {
                var config = JsonUtility.FromJson<LinkSettings>(File.ReadAllText(path));
                if (!string.IsNullOrWhiteSpace(config?.url) && !string.IsNullOrWhiteSpace(config.id))
                {
                    dockLink = config.mode=="dock";
                    server = config.url;
                    planId = config.id;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("Cannot read headset connection file: " + e.GetType().Name);
            }
        }

        internal void ReloadDock()
        {
            dockLink=false;
            ReadHeadsetLink();
            if(dockLink){OpenDock(planId);return;}
            status="LOAD A WEB DOCK LINK FIRST";
            Seek(replay.Step);
        }

        private void ReloadPlan()
        {
            if (loading) return;
            if (Application.platform == RuntimePlatform.Android) ReadHeadsetLink();
            if(dockLink){OpenDock(planId);return;}
            StartCoroutine(Fetch());
        }

        private IEnumerator Fetch()
        {
            string key = planId.Trim();
            if (!Uri.TryCreate(server.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != "http" && uri.Scheme != "https") || !string.IsNullOrEmpty(uri.UserInfo) ||
                uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
                !Regex.IsMatch(key, "^[0-9a-f]{64}$"))
            {
                status = "ENTER SERVER URL AND 64-CHARACTER PLAN ID";
                Seek(replay.Step);
                if (smoke) FailSmoke(status);
                yield break;
            }

            loading = true;
            status = "LOADING";
            Seek(replay.Step);
            using (var request = UnityWebRequest.Get(new Uri(uri, "api/plans/" + key).AbsoluteUri))
            {
                request.timeout = 8;
                yield return request.SendWebRequest();
                loading = false;
                if (request.result != UnityWebRequest.Result.Success)
                {
                    status = request.responseCode == 404 ? "PLAN NOT FOUND" : "SERVER UNREACHABLE";
                    Seek(replay.Step);
                    if (smoke) FailSmoke(status + " " + request.error);
                    yield break;
                }
                status = "";
                try { Show(PlanSnapshot.Parse(request.downloadHandler.text), "LIVE " + key.Substring(0,8)); }
                catch (Exception e)
                {
                    status = "INVALID PLAN RESPONSE";
                    Seek(replay.Step);
                    if (smoke) FailSmoke(e.Message);
                    yield break;
                }
            }
            if (smoke) yield return VerifyLive();
        }

        private IEnumerator VerifyLive()
        {
            if (snapshot.plan.boxes.Length != 6 || snapshot.plan.moves != 1 ||
                Math.Abs(snapshot.plan.offset - 17.5) > .001 || replay.Count != 8)
            { FailSmoke("Unexpected live six-box result"); yield break; }
            GoToStop();
            GoToStop();
            if (replay.Current?.code != "F" || replay.Current.action != "暂移" ||
                replay.Contains("F") || cargo["F"].activeSelf)
            { FailSmoke("Unexpected stop 2 event or box visibility"); yield break; }
            Seek(6);
            if (!replay.Contains("F") || !cargo["F"].activeSelf)
            { FailSmoke("F was not restored"); yield break; }
            Seek(0);
            if (!string.IsNullOrEmpty(screenshot))
            {
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(screenshot);
                for (int i = 0; i < 60 && !File.Exists(screenshot); i++) yield return null;
                if (!File.Exists(screenshot)) { FailSmoke("Screenshot was not produced"); yield break; }
            }
            Debug.Log("ZHIZAI_HTTP_OK: same saved plan, 6 boxes, stop 2 F move/restore, offset 17.5 cm");
            Application.Quit(0);
        }

        private void FailSmoke(string message)
        {
            Debug.LogError("ZHIZAI_HTTP_FAILED: " + message);
            Application.Quit(1);
        }

        private void OnGUI()
        {
            if (rig == null || rig.IsHeadset || smoke) return;
            GUILayout.BeginArea(new Rect(17, 15, Mathf.Min(Screen.width-34, 530), 158), GUI.skin.box);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("ROBOT LAB   /   ORDER")) OpenLab();
            if (GUILayout.Button("BENCH TEST   /   6-AXIS")) OpenRobot();
            GUILayout.EndHorizontal();
            GUI.SetNextControlName("Endpoint");
            server = GUILayout.TextField(server, 200);
            GUI.SetNextControlName("PlanKey");
            planId = GUILayout.TextField(planId, 64);
            GUILayout.BeginHorizontal();
            GUI.enabled = !loading;
            if (GUILayout.Button("R6 + FLEET")) OpenDock(planId.Trim().Length==0?"fleet":planId.Trim());
            if (GUILayout.Button("Load Web plan")) ReloadPlan();
            if (GUILayout.Button("Offline sample")) LoadSample();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Label("Left / Right: steps     N: next stop     R: reset\nRight drag / wheel: orbit and zoom");
            GUILayout.EndArea();
        }
    }

    public sealed class WorldButton : MonoBehaviour
    {
        public Action Action;
    }
}

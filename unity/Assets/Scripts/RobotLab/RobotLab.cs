using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.XR;

namespace ZhiZai.Robotics
{
    public sealed partial class RobotLab : MonoBehaviour
    {
        [Serializable] sealed class Key { public string id; }
        Workbench bench;
        CrossingSkill learned;
        string skillDir=>Path.Combine(Archive.Root,"crossing-v1");
        Session sim;
        StationView view;
        string url,plan,layout="plain",message="",shot;
        readonly bool xr=Application.platform==RuntimePlatform.Android;
        bool trigger,grip,requireRelease,grasp,busy,valid,smoke;
        float oldDt,oldDistance,angle=-45,elev=19,range=2.52f;
        int oldSamples;
        bool follow;
        Pose hand;
        PlanSnapshot snapshot;
        Batch batch;
        bool builtin;
        readonly List<XRInputSubsystem> subs=new List<XRInputSubsystem>();
        string Mode => xr ? "vr" : "desktop";
        string TaskKey => plan+"-"+layout+"-"+sim.cell.config.version;
        string cache => Path.Combine(Archive.Root,plan+".plan");
        string last => Path.Combine(Archive.Root,TaskKey+".last");

        public void Bind(Workbench previous,string endpoint,string id,string screenshot)
        {
            bench=previous; shot=screenshot;
            var args=Environment.GetCommandLineArgs();
            smoke=Array.IndexOf(args,"-robot-smoke")>=0;
            oldDt=Time.fixedDeltaTime; Time.fixedDeltaTime=Arm.Dt;
            oldDistance=QualitySettings.shadowDistance;
            oldSamples=QualitySettings.antiAliasing;
            QualitySettings.shadowDistance=6;
            if(!xr) QualitySettings.antiAliasing=4;
            Directory.CreateDirectory(Archive.Root);
            if (Uri.TryCreate(endpoint,UriKind.Absolute,out var server) &&
                (server.Scheme=="http" || server.Scheme=="https") && server.UserInfo=="" &&
                server.AbsolutePath=="/" && server.Query=="" && server.Fragment=="")
                url=server.GetLeftPart(UriPartial.Authority);
            builtin=id.Length==0;
            Sample(builtin && Array.IndexOf(args,"-stack")>=0);
            int bulk=Array.IndexOf(args,"-bulk");
            if(bulk>=0 && bulk+1<args.Length)
            {
                builtin=false;valid=false;fleet=true;
                fast=Array.IndexOf(args,"-bulk-check")>=0;
                smoke=fast;
                StartCoroutine(Fleet(args[bulk+1]));return;
            }
            if (id.Length>0)
            {
                valid=false;
                if (!Regex.IsMatch(id,"^[0-9a-f]{64}$") || url==null)
                    message="INVALID SERVER OR PLAN";
                else {plan=id;StartCoroutine(Load());}
            }
            else message="LOCAL SAMPLE";
        }

        void Sample(bool stack)
        {
            string json=Resources.Load<TextAsset>(stack?"BatchPlan":"CellPlan").text;
            plan=JsonUtility.FromJson<Key>(json).id;
            snapshot=PlanSnapshot.Parse(json);
            batch=stack ? Batch.Parse(Resources.Load<TextAsset>("BatchTask").text,plan) : null;
            Switch(stack?"stack":"plain");
        }

        void Switch(string scene)
        {
            var next=new Cell(snapshot,scene,batch);
            sim?.Stop();
            view?.Dispose(); layout=scene;
            sim=new Session(next,plan);
            learned=smoke?null:CrossingSkill.Find(skillDir,next);
            sim.finished=Save;
            view=new StationView(transform,next,Button);
            valid=true;Clear();
            Draw();
        }

        IEnumerator Load()
        {
            busy=true;message="LOADING";
            bool online=false;
            string json=null,recipe=null;
            using(var req=UnityWebRequest.Get(url+"/api/plans/"+plan))
            {
                req.timeout=6;
                yield return req.SendWebRequest();
                online=req.result==UnityWebRequest.Result.Success;
                try
                {
                    if (!online && (req.responseCode>0 || !File.Exists(cache)))
                        throw new IOException("PLAN UNAVAILABLE");
                    json=online ? req.downloadHandler.text : File.ReadAllText(cache);
                    snapshot=PlanSnapshot.Parse(json);
                }
                catch(Exception ex) {json=null;valid=false;message=ex.Message;}
            }
            bool stack=json!=null && snapshot.plan.boxes.Length>=3;
            if(stack && online)
            {
                using(var task=UnityWebRequest.Get(url+"/api/robotics/tasks/"+plan+"-stack-stack-1"))
                {
                    task.timeout=8;
                    yield return task.SendWebRequest();
                    if(task.result==UnityWebRequest.Result.Success) recipe=task.downloadHandler.text;
                }
            }
            if(json!=null)
            {
                try
                {
                    if(stack && !online && File.Exists(cache+".stack")) recipe=File.ReadAllText(cache+".stack");
                    if(stack && recipe==null) throw new IOException("CREATE STACK TASK IN WEB");
                    batch=stack ? Batch.Parse(recipe,plan) : null;
                    Switch(stack?"stack":"plain");
                    message=online ? "CONNECTED" : "CACHED PLAN";
                }
                catch(Exception ex) {valid=false;message=ex.Message;}
                if(valid && online)
                {
                    try
                    {
                        if(stack) File.WriteAllText(cache+".stack",recipe);
                        File.WriteAllText(cache,json);
                    }
                    catch(IOException){message="CACHE WRITE FAILED";}
                }
            }
            busy=false;
            if (smoke)
            {
                if (!valid) {Debug.LogError(message);Application.Quit(2);}
                else StartCoroutine(Smoke());
            }
        }

        void Save(Clip data)
        {
            try
            {
                string file=Archive.Store(data);
                if (data.result.success && data.result.mode!="replay" && !smoke)
                    File.WriteAllText(last,file);
                message="LOCAL  /  SYNC TO UPLOAD";
                if(!smoke) File.WriteAllText(file+".pending",TaskKey);
            }
            catch(Exception ex) {message="SAVE FAILED";Debug.LogError(ex.Message);}
        }

        IEnumerator Post(string path,string json,Action<bool> result)
        {
            using(var req=new UnityWebRequest(url+"/api/robotics/"+path,"POST"))
            {
                req.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.downloadHandler=new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type","application/json");
                req.timeout=15;
                yield return req.SendWebRequest();
                bool ok=req.result==UnityWebRequest.Result.Success;
                if (!ok)
                {
                    message="SYNC ERROR "+req.responseCode;
                    Debug.LogWarning(message+" "+req.downloadHandler.text);
                }
                result(ok);
            }
        }

        bool uploaded;
        IEnumerator Sync(bool test=false)
        {
            if(url==null) {message="CHECK SERVER";yield break;}
            busy=true; uploaded=false;message="SYNCING";
            bool ok=false;
            bool stack=layout=="stack";
            if (plan==JsonUtility.FromJson<Key>(Resources.Load<TextAsset>(stack?"BatchPlan":"CellPlan").text).id)
            {
                yield return Post(stack?"batch-sample":"sample","{}",v=>ok=v);
                if(!ok){busy=false;yield break;}
            }
            yield return Post("tasks","{\"plan_id\":\""+plan+"\",\"layout\":\""+layout+"\"}",v=>ok=v);
            if(!ok){busy=false;yield break;}
            var files=test ? new[]{Path.Combine(Archive.Root,sim.clip.result.id+".json")} :
                Directory.GetFiles(Archive.Root,"*.pending")
                    .Where(f=>File.ReadAllText(f)==TaskKey).Select(f=>Path.ChangeExtension(f,null)).ToArray();
            foreach(string file in files)
            {
                var clip=Archive.Read(file);
                bool full=clip.frames.Count>0 && (stack || clip.result.mode!="replay");
                yield return Post("tasks/"+TaskKey+(full?"/demonstrations":"/runs"),
                    full?File.ReadAllText(file):JsonUtility.ToJson(clip.result),v=>ok=v);
                if(!ok){busy=false;yield break;}
                if(!test) File.Delete(file+".pending");
            }
            message="SYNCED  /  "+files.Length;busy=false;uploaded=true;
        }

        void Clear()
        {
            grasp=grip=false;requireRelease=true;sim.clutch.Release();
        }

        void Button(string key)
        {
            if (busy || smoke) return;
            if(fleet && key!="PAUSE" && key!="STOP" && key!="TAKE") return;
            if (key=="BACK")
            {
                sim.Stop();Time.fixedDeltaTime=oldDt;
                QualitySettings.shadowDistance=oldDistance;
                if(!xr) QualitySettings.antiAliasing=oldSamples;
                view.Dispose();gameObject.SetActive(false);
                bench.gameObject.SetActive(true); Destroy(gameObject);return;
            }
            if (!valid) return;
            Clear();
            try
            {
                switch(key)
                {
                    case "LEARN":
                        var skill=CrossingSkill.Extract(sim);
                        if(skill==null){message="NO VALID DEMO";break;}
                        skill.Save(skillDir);learned=skill;
                        message=$"SAVED GAP {learned.margin*1000:F0} mm";break;
                    case "SMART": StartAuto(true);break;
                    case "AUTO": StartAuto();break;
                    case "TAKE": sim.Take(Mode);message="";break;
                    case "TEACH": sim.Begin(Mode);break;
                    case "STOP": sim.Stop();break;
                    case "RESET": sim.Reset();message="";break;
                    case "PAUSE": sim.Pause(true);break;
                    case "PLAY":
                        if (sim.running || sim.phase==Phase.Paused || sim.phase==Phase.Assist) break;
                        if (!File.Exists(last)) {message="NO SUCCESSFUL CLIP";break;}
                        sim.Play(Archive.Read(File.ReadAllText(last)));break;
                    case "BATCH":
                        if(builtin && (sim.phase==Phase.Ready || sim.phase==Phase.Success || sim.phase==Phase.Failed))
                        { Sample(layout!="stack");message="LOCAL SAMPLE"; }
                        break;
                    case "SCENE":
                        if (sim.phase==Phase.Ready || sim.phase==Phase.Success || sim.phase==Phase.Failed)
                        {
                            if(builtin && (layout=="west" || layout=="stack")) Sample(layout=="west");
                            else if(layout!="stack") Switch(layout=="plain" ? "guard" : layout=="guard" ? "east" :
                                layout=="east" ? "west" : "plain");
                            message=layout=="stack" && !builtin?"STACK TASK LOCKED":"";
                        }
                        break;
                    case "SYNC": if (!sim.running) StartCoroutine(Sync());break;
                }
            }
            catch(Exception ex) {message=ex.Message;}
        }

        void OnApplicationFocus(bool focus)
        {
            if (!focus && sim!=null && !smoke) {sim.Pause();Clear();}
        }

        void Update()
        {
            if(fleet && !valid)return;
            if (smoke) return;
            if (xr) ReadXR();
            else
            {
                if (Input.GetMouseButton(1))
                {
                    angle+=Input.GetAxis("Mouse X")*3;
                    elev=Mathf.Clamp(elev-Input.GetAxis("Mouse Y")*3,4,80);
                }
                range=Mathf.Clamp(range-.15f*Input.mouseScrollDelta.y,1.1f,3);
                if(Input.GetKeyDown(KeyCode.F)) follow=!follow;
                if (Input.GetMouseButtonDown(0) && Input.mousePosition.y>78 &&
                    Physics.Raycast(view.camera.ScreenPointToRay(Input.mousePosition),out var hit) &&
                    hit.collider.TryGetComponent<WorldButton>(out var b)) b.Action();
                if (Input.GetKeyDown(KeyCode.Space) && sim.phase==Phase.Manual) grasp=true;
                if (Input.GetKeyDown(KeyCode.P)) Button("PAUSE");
            }
            Draw();
        }

        static bool Tracked(InputDevice d,out Pose pose)
        {
            pose=Pose.identity;
            if (!d.isValid || !d.TryGetFeatureValue(CommonUsages.isTracked,out bool tracked) ||
                !tracked || !Rig.Pose(d,out var pos,out var rot)) return false;
            pose=new Pose(pos,rot);return true;
        }

        void ReadXR()
        {
            var d=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            SubsystemManager.GetInstances(subs);
            var origin=subs.Exists(s=>s.running && (s.GetTrackingOriginMode()&TrackingOriginModeFlags.Floor)!=0)
                ? Vector3.zero : Vector3.up*1.55f;
            if(!Tracked(InputDevices.GetDeviceAtXRNode(XRNode.Head),out var head) ||
                !Tracked(d,out hand) || !d.TryGetFeatureValue(CommonUsages.gripButton,out bool g) ||
                !d.TryGetFeatureValue(CommonUsages.triggerButton,out bool t))
            {
                view.ray.enabled=false;sim.Pause();Clear();trigger=true;return;
            }
            view.camera.transform.SetPositionAndRotation(origin+head.position,head.rotation);
            var ray=new Ray(origin+hand.position,hand.rotation*Vector3.forward);
            bool hit=Physics.Raycast(ray,out var h,4f);
            view.ray.enabled=!g;
            view.ray.positionCount=2;
            view.ray.SetPosition(0,ray.origin);view.ray.SetPosition(1,hit?h.point:ray.GetPoint(3));
            if (!g) {sim.clutch.Release();requireRelease=false;grasp=false;}
            grip=g && !requireRelease;
            if (t && !trigger)
            {
                if (!g && hit && h.collider.TryGetComponent<WorldButton>(out var button)) button.Action();
                else if (grip && sim.phase==Phase.Manual) grasp=true;
            }
            trigger=t;
        }

        static float Axis(KeyCode plus,KeyCode minus) =>
            (Input.GetKey(plus)?1:0)-(Input.GetKey(minus)?1:0);

        void FixedUpdate()
        {
            if (smoke || !valid || !sim.running) return;
            var c=sim.cell;
            Pose p=c.tool;
            if (sim.phase==Phase.Auto)
            {
                // Advance whole simulation steps, preserving the original IK and contact checks.
                int n=fleet ? stepsPerTick : 1;
                for(int i=0;i<n && sim.phase==Phase.Auto;i++)AutoStep();
                return;
            }
            if (sim.phase==Phase.Replay || c.settling>0) {sim.Advance("hold",p);grasp=false;return;}
            if(c.clearing)
            {
                grasp=false;
                var up=new Pose(Vector3.MoveTowards(c.tool.position,c.Dock.position,.003f),Quaternion.identity);
                sim.Advance("move",up);
                return;
            }
            if (grasp)
            {
                var dock=c.Dock;
                float d=Vector3.Distance(p.position,dock.position);
                float a=Quaternion.Angle(p.rotation,dock.rotation);
                if (d<=.025f && a<=12 && (d>.0001f || a>.1f))
                {
                    // Low speed alignment is itself recorded and collision checked.
                    if (a<=.1f) p.position=Vector3.MoveTowards(p.position,dock.position,.002f);
                    p.rotation=Quaternion.RotateTowards(p.rotation,dock.rotation,1.25f);
                    sim.Advance("move",p);
                    if (sim.clip.frames[sim.ticks-1].fault!="") Clear();
                    return;
                }
                sim.Advance(c.holding?"open":"close",p);Clear();return;
            }
            if (xr)
            {
                if (!grip) {sim.Advance("hold",p);return;}
                var target=sim.clutch.Map(hand,p);
                sim.Advance("move",target);
                if (sim.clip.frames[sim.ticks-1].fault!="") Clear();
            }
            else
            {
                var delta=new Vector3(Axis(KeyCode.D,KeyCode.A),Axis(KeyCode.E,KeyCode.Q),Axis(KeyCode.W,KeyCode.S));
                var spin=new Vector3(Axis(KeyCode.I,KeyCode.K),Axis(KeyCode.L,KeyCode.J),Axis(KeyCode.O,KeyCode.U));
                float speed=Input.GetKey(KeyCode.LeftShift)?.001f:.006f;
                p.position+=delta*speed;
                p.rotation=Input.GetKey(KeyCode.H) ? Quaternion.RotateTowards(p.rotation,Quaternion.identity,2)
                    : Quaternion.Euler(spin*speed*220)*p.rotation;
                bool moving=delta!=Vector3.zero || spin!=Vector3.zero || Input.GetKey(KeyCode.H);
                sim.Advance(moving?"move":"hold",p);
            }
        }

        void Draw()
        {
            if (!xr)
            {
                var r=Quaternion.Euler(elev,angle,0);
                var focus=follow ? sim.cell.tool.position : new Vector3(0,.17f,.32f);
                view.camera.transform.SetPositionAndRotation(view.origin+focus-r*Vector3.forward*range*(follow ? .39f : 1),r);
            }
            var c=sim.cell;
            string target=c.done ? "COMPLETE" : (c.holding?"PLACE  ":"PICK  ")+c.current.code;
            if(c.clearing) target="RETRACT";
            else if(c.stacked && !c.done) target+="  "+(c.current.column==0?"A":"B")+c.current.layer;
            var delta=c.done ? Vector3.zero : c.Dock.position-c.tool.position;
            if(!valid) view.Draw(Phase.Failed,"INPUT BLOCKED",message,"","","");
            else view.Draw(sim.phase,$"{layout.ToUpper()}  /  {sim.phase}    {c.index}/{c.items.Length}",
                $"{target}    {sim.ticks/30f:F1} s",
                $"XYZ mm   {delta.x*1000:F0}   {delta.y*1000:F0}   {delta.z*1000:F0}",
                sim.status,$"{plan.Substring(0,8)}   {message}");
        }

        void OnGUI()
        {
            if (xr || smoke) return;
            if(fleet)
            {
                FleetPanel();return;
            }
            GUILayout.BeginArea(new Rect(0,Screen.height-76,Screen.width,76),GUI.skin.box);
            GUILayout.BeginHorizontal();
            if(builtin && GUILayout.Button(layout=="stack"?"TWO BOX":"BATCH",GUILayout.Height(29))) Button("BATCH");
            foreach (string k in new[]{"SMART","LEARN","AUTO","TAKE","TEACH","STOP","PLAY","RESET","PAUSE","SCENE","SYNC","BACK"})
                if (GUILayout.Button(k,GUILayout.Height(29))) Button(k);
            GUILayout.EndHorizontal();
            GUILayout.Label("  A/D X    Q/E Y    S/W Z     IK JL UO rotate    H level    Shift fine    Space vacuum    P pause    RMB orbit    Scroll zoom    F tool view");
            if(follow)
            {
                var delta=sim.cell.done ? Vector3.zero : (sim.cell.Dock.position-sim.cell.tool.position)*1000;
                GUILayout.Label($"  {sim.phase}   {sim.status}      XYZ mm   {delta.x:F0}   {delta.y:F0}   {delta.z:F0}     {message}");
            }
            GUILayout.EndArea();
        }
    }
}

using System;
using System.IO;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.Networking;
using ZhiZai.Robotics;

namespace ZhiZai
{

    public sealed class Workbench : MonoBehaviour
    {
        StationView view;
        Session sim;
        Job job;
        Clip last;
        bool recording,practice,trigger,grip,fine,tracked,locked,request,align,syncing;
        int choice,seq,play=-1;
        Pose hand=Pose.identity;
        readonly System.Collections.Generic.List<XRInputSubsystem> systems=new System.Collections.Generic.List<XRInputSubsystem>();
        double inputTime;
        string url,actor,folder,message="TASK / RECORD",pending;
        int probeViews;
        Camera probe;
        RenderTexture probeRT;
        Texture2D probeTexture;
        string probeDir;
        double lastProbe;
        StreamWriter journal;
        float stopUntil;
        bool xr=>Application.platform==RuntimePlatform.Android;
        Phase PhaseNow=>play>=0?Phase.Replay:recording?sim.phase:Phase.Ready;
        static string Arg(string key,string value)
        {
            var args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,key);
            return i<0?value:args[i+1];
        }

        [Serializable] class Settings { public string endpoint,operator_id; public int probeViews=0; }
        void Awake()
        {
            Time.fixedDeltaTime=Arm.Dt;
            Application.targetFrameRate=72;
            RenderSettings.ambientLight=new Color(.78f,.80f,.83f);
            QualitySettings.shadowDistance=6;
            folder=Path.Combine(Application.persistentDataPath,"studio");
            Directory.CreateDirectory(folder);
            var config=Path.Combine(folder,"settings.json");
            url=Arg("-api","http://127.0.0.1:8765")+"/api/v2";
            actor=Arg("-operator","local");
            if(File.Exists(config))
            {
                var settings=JsonUtility.FromJson<Settings>(File.ReadAllText(config));
                url=settings.endpoint.TrimEnd('/')+"/api/v2";
                actor=settings.operator_id;
                probeViews=Mathf.Clamp(settings.probeViews,0,2);
            }
            var render=Arg("-render-clip",null);
            if(render!=null){StartCoroutine(RenderClip(render));return;}
            if(Arg("-fixtures",null)!=null)
            {
                try
                {
                    StudioCheck.Run();
                    var dir=Arg("-fixtures",null);
                    Directory.CreateDirectory(dir);
                    for(int i=0;i<4;i++)
                    {
                        var clip=StudioCheck.Exercise(Job.Sample(i));
                        File.WriteAllText(Path.Combine(dir,clip.task.id+".json"),JsonUtility.ToJson(clip));
                    }
                    Application.Quit(0);
                }
                catch(Exception e){Debug.LogException(e);Application.Quit(1);}
                return;
            }
            Recover();
            Select(Job.Sample(0));
            var files=new DirectoryInfo(folder).GetFiles("*.clip");
            Array.Sort(files,(a,b)=>b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            if(files.Length>0)last=JsonUtility.FromJson<Clip>(File.ReadAllText(files[0].FullName));
        }

        void Select(Job task,string mode="practice")
        {
            var next=new Session(task,mode,xr?"pico":"desktop",actor);
            view?.Dispose();
            job=task;sim=next;
            view=new StationView(transform,sim.cell,Button);
            play=-1;Clear();
            if(!xr)
            {
                var r=Quaternion.Euler(24,-18,0);
                view.camera.transform.SetPositionAndRotation(view.origin+new Vector3(0,.18f,.34f)-r*Vector3.forward*2.25f,r);
            }
        }

        void Clear()
        {
            sim.clutch.Release();grip=request=align=false;locked=true;trigger=true;
        }
        void Recover()
        {
            foreach(string path in Directory.GetFiles(folder,"*.partial"))
            {
                var dest=Path.ChangeExtension(path,"clip");
                if(File.Exists(dest))continue;
                try
                {
                    using(var reader=File.OpenText(path))
                    {
                        var header=reader.ReadLine();
                        if(string.IsNullOrEmpty(header))continue;
                        var old=JsonUtility.FromJson<Clip>(header);
                        string line;
                        while((line=reader.ReadLine())!=null)
                        {
                            if(!line.EndsWith("}"))break;
                            if(line.StartsWith("{\"name\""))old.events.Add(JsonUtility.FromJson<Marker>(line));
                            else old.frames.Add(JsonUtility.FromJson<Frame>(line));
                        }
                        old.outcome="aborted";
                        old.events.Add(new Marker{name="aborted",step=old.frames.Count,
                            time=old.frames.Count==0?0:old.frames[old.frames.Count-1].time});
                        File.WriteAllText(dest+".recover",JsonUtility.ToJson(old));
                        File.Move(dest+".recover",dest);
                    }
                    message="RECOVERED / REVIEW";
                }
                catch(ArgumentException e){Debug.LogError("Invalid partial "+path+": "+e.Message);}
            }
        }

        void Save()
        {
            if(!recording)return;
            last=sim.clip;
            string path=Path.Combine(folder,last.id);
            File.WriteAllText(path+".tmp",JsonUtility.ToJson(last));
            File.Move(path+".tmp",path+".clip");
            journal.Dispose();journal=null;
            File.Delete(path+".partial");
            recording=false;Clear();message=last.outcome+" / SAVED";
            if(!practice && isActiveAndEnabled)StartCoroutine(Sync());
        }
        void OnApplicationQuit(){if(recording){sim.End("aborted");Save();}}
        void OnApplicationFocus(bool focus){if(!focus)Pause("focus_lost");}
        void Pause(string reason)
        {
            if(!recording||sim.phase!=Phase.Manual)return;
            sim.Pause(reason);Clear();message=reason+" / PAUSE TO RESUME";
            journal.WriteLine(JsonUtility.ToJson(sim.clip.events[sim.clip.events.Count-1]));journal.Flush();
        }
        void Button(string key)
        {
            if(key=="SYNC"){StartCoroutine(Sync());return;}
            if(key=="PAUSE"&&recording)
            {
                if(sim.phase==Phase.Paused && (!xr||tracked))
                {sim.Resume();Clear();message="REGRIP";}
                else Pause("paused");
                return;
            }
            if(recording)
            {
                if(key=="STOP"||key=="FAIL")
                {
                    if(pending==key && Time.unscaledTime<stopUntil)
                    {sim.End(key=="FAIL"?"failed":"aborted");Save();}
                    else {pending=key;stopUntil=Time.unscaledTime+3;message="CONFIRM "+key;}
                }
                return;
            }
            if(key=="FETCH"){StartCoroutine(Fetch());return;}
            if(key=="TASK"){choice=(choice+1)%4;Select(Job.Sample(choice));message="LOCAL";return;}
            if(key=="RESET"){Select(job);message="READY";return;}
            if(key=="PLAY" && last!=null && last.frames.Count>0)
            {Select(last.task);play=0;message="READ ONLY";return;}
            if(key!="PRACTICE" && key!="RECORD")return;
            practice=key=="PRACTICE";
            Select(job,practice?"practice":"formal");
            if(probeViews>0)
            {
                probeDir=Path.Combine(folder,sim.clip.id+".probe");
                Directory.CreateDirectory(probeDir);
                if(!probe)
                {
                    probe=new GameObject("Timing probe",typeof(Camera)).GetComponent<Camera>();
                    probe.enabled=false;
                    probe.stereoTargetEye=StereoTargetEyeMask.None;
                    probe.nearClipPlane=.022f;
                    probe.cullingMask &= ~(1<<5);
                    probeRT=new RenderTexture(320,240,24);
                    probe.targetTexture=probeRT;
                    probeTexture=new Texture2D(320,240,TextureFormat.RGB24,false);
                }
            }
            journal=new StreamWriter(Path.Combine(folder,sim.clip.id+".partial"));
            journal.WriteLine(JsonUtility.ToJson(sim.clip));journal.Flush();
            pending=null;recording=true;message=practice?"ASSIST ON":"MANUAL";
        }

        IEnumerator Fetch()
        {
            using(var r=UnityWebRequest.Get(url+"/tasks/current"))
            {
                r.timeout=5;yield return r.SendWebRequest();
                if(recording)yield break;
                if(r.result!=UnityWebRequest.Result.Success){message="FETCH "+r.responseCode;yield break;}
                Select(JsonUtility.FromJson<Job>(r.downloadHandler.text));message="WEB TASK";
            }
        }
        IEnumerator Sync()
        {
            if(syncing)yield break;
            syncing=true;
            try
            {
                foreach(string file in Directory.GetFiles(folder,"*.clip"))
                {
                    if(File.Exists(file+".sent"))continue;
                    var clip=JsonUtility.FromJson<Clip>(File.ReadAllText(file));
                    if(clip.mode!="formal")continue;
                    var bytes=File.ReadAllBytes(file);
                    var path=url+"/episodes/"+clip.id;
                    const int size=1024*1024;
                    int count=(bytes.Length+size-1)/size;
                    for(int i=0;i<=count;i++)
                    {
                        var body=i<count?new byte[Math.Min(size,bytes.Length-i*size)]:Encoding.UTF8.GetBytes(count.ToString());
                        if(i<count)Buffer.BlockCopy(bytes,i*size,body,0,body.Length);
                        using(var r=UnityWebRequest.Put(path+(i<count?"/parts/"+i:"/finalize"),body))
                        {
                            r.timeout=8;yield return r.SendWebRequest();
                            if(r.result!=UnityWebRequest.Result.Success){message="LOCAL / RETRY "+r.responseCode;yield break;}
                        }
                    }
                    File.WriteAllText(file+".sent",clip.id);
                }
                message="SYNC OK";
            }
            finally{syncing=false;}
        }
        bool Track(InputDevice d,out Pose pose)
        {
            pose=Pose.identity;
            if(!d.TryGetFeatureValue(CommonUsages.isTracked,out bool t)||!t||
               !d.TryGetFeatureValue(CommonUsages.devicePosition,out var p)||
               !d.TryGetFeatureValue(CommonUsages.deviceRotation,out var r))return false;
            pose=new Pose(p,r);return true;
        }
        void Update()
        {
            if(view==null || rendering)return;
            var c=sim.cell;
            if(play>=0){view.Show(play==last.frames.Count?last.frames[play-1].after:last.Before(play));}
            else
            {
                var d=c.Dock.position-c.tool.position;
                view.Draw(PhaseNow,job.kind.ToUpper()+"  "+PhaseNow+"  "+(fine?"FINE":""),
                    (c.holding?"PLACE ":"PICK ")+job.model+"  "+(sim.clip.frames.Count/30f).ToString("F1")+" s",
                    $"mm {d.x*1000:F0} {d.y*1000:F0} {d.z*1000:F0}   {Quaternion.Angle(c.tool.rotation,c.Dock.rotation):F1} deg",
                    sim.status,message);
            }
            seq++;inputTime=Time.realtimeSinceStartupAsDouble;
            if(!xr)
            {
                if(Input.GetKeyDown(KeyCode.R))Button("RECORD");
                if(Input.GetKeyDown(KeyCode.T))Button("TASK");
                if(Input.GetKeyDown(KeyCode.F))Button("FETCH");
                if(Input.GetKeyDown(KeyCode.B))Button("PLAY");
                if(Input.GetKeyDown(KeyCode.Escape))Button("STOP");
                if(Input.GetMouseButtonDown(0))Click(view.camera.ScreenPointToRay(Input.mousePosition));
                if(recording && sim.phase==Phase.Manual && Input.GetKeyDown(KeyCode.Space))request=true;
                if(Input.GetKeyDown(KeyCode.P))Button("PAUSE");
                fine=Input.GetKey(KeyCode.LeftShift);
                return;
            }
            var right=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            var left=InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            tracked=Track(InputDevices.GetDeviceAtXRNode(XRNode.Head),out var h) && Track(right,out hand);
            if(!tracked||!right.TryGetFeatureValue(CommonUsages.gripButton,out bool g)||
               !right.TryGetFeatureValue(CommonUsages.triggerButton,out bool t))
            {Pause("tracking_lost");Clear();view.ray.enabled=false;return;}
            SubsystemManager.GetInstances(systems);
            var offset=systems.Exists(x=>x.running && (x.GetTrackingOriginMode()&TrackingOriginModeFlags.Floor)!=0)
                ? Vector3.zero : Vector3.up*1.55f;
            view.camera.transform.SetPositionAndRotation(offset+h.position,h.rotation);
            left.TryGetFeatureValue(CommonUsages.gripButton,out bool slow);
            if(fine!=slow || !g)sim.clutch.Release();
            fine=slow;
            if(!g && !t)locked=false;
            grip=g&&!locked;
            Ray ray=new Ray(hand.position+offset,hand.rotation*Vector3.forward);
            view.ray.enabled=!g;view.ray.positionCount=2;
            view.ray.SetPosition(0,ray.origin);view.ray.SetPosition(1,ray.GetPoint(2));
            if(t&&!trigger)
            {
                if(!g && !locked)Click(ray);
                else if(grip && recording && sim.phase==Phase.Manual)request=true;
            }
            trigger=t;
        }
        void Click(Ray ray)
        {
            if(Physics.Raycast(ray,out var hit,5)&&hit.collider.TryGetComponent<WorldButton>(out var b))b.Action();
        }
        static float Key(KeyCode a,KeyCode b)=>(Input.GetKey(a)?1:0)-(Input.GetKey(b)?1:0);
        void FixedUpdate()
        {
            if(play>=0){if(play<last.frames.Count)play++;return;}
            if(!recording || sim.phase!=Phase.Manual || (xr&&!tracked))return;
            var c=sim.cell;var target=c.tool;
            var f=new Frame {owner="human",hand=State.Pack(hand),grip=grip,trigger=request,
                input_seq=seq,input_time=inputTime,fine=fine,tracked=tracked};
            string op="hold";
            if(request||align)
            {
                request=false;
                var dock=c.Dock;
                var d=Vector3.Distance(target.position,dock.position);
                var a=Quaternion.Angle(target.rotation,dock.rotation);
                if(practice && d<=.025f && a<=12 && (d>.0001f||a>.1f))
                {
                    align=true;f.owner="assist";op="move";
                    target.rotation=Quaternion.RotateTowards(target.rotation,dock.rotation,1.25f);
                    if(a<=.1f)target.position=Vector3.MoveTowards(target.position,dock.position,.002f);
                }
                else {align=false;op=c.holding?"open":"close";}
            }
            else if(xr&&grip){target=sim.clutch.Map(hand,target,fine?.1f:1);op="move";}
            else if(!xr)
            {
                float speed=fine?.001f:.006f;
                var delta=new Vector3(Key(KeyCode.D,KeyCode.A),Key(KeyCode.E,KeyCode.Q),Key(KeyCode.W,KeyCode.S));
                var spin=new Vector3(Key(KeyCode.I,KeyCode.K),Key(KeyCode.L,KeyCode.J),Key(KeyCode.O,KeyCode.U));
                if(delta!=Vector3.zero||spin!=Vector3.zero){target.position+=delta*speed;
                    target.rotation=Quaternion.Euler(spin*speed*220)*target.rotation;op="move";}
            }
            sim.Step(f,op,target);
            journal.WriteLine(JsonUtility.ToJson(f));
            if(f.step%30==0)journal.Flush();
            if(f.fault!=""||op=="close"||op=="open")
            {
                if(xr)InputDevices.GetDeviceAtXRNode(XRNode.RightHand).SendHapticImpulse(0,f.fault!=""?.8f:.32f,.09f);
                Clear();
            }
            if(sim.phase!=Phase.Manual)Save();
        }

        // Optional low-rate timing experiment. Never substitute these frames for offline views.
        void LateUpdate()
        {
            if(!recording || sim.phase!=Phase.Manual || probeViews==0 ||
                Time.realtimeSinceStartupAsDouble-lastProbe<.2)return;
            lastProbe=Time.realtimeSinceStartupAsDouble;
            int step=sim.clip.frames.Count;
            var tcp=sim.cell.tool;
            for(int i=0;i<probeViews;i++)
            {
                var at=i==1?tcp.position+tcp.rotation*new Vector3(.045f,.055f,0):new Vector3(.16f,1.12f,-.9f);
                var look=i==1?tcp.position+tcp.rotation*new Vector3(0,-.025f,0):new Vector3(0,.17f,.39f);
                probe.fieldOfView=i==1?92:46;
                probe.transform.SetPositionAndRotation(view.origin+at,Quaternion.LookRotation(look-at,i==1?tcp.rotation*Vector3.forward:Vector3.up));
                var previous=RenderTexture.active;
                double start=Time.realtimeSinceStartupAsDouble;
                probe.Render();
                RenderTexture.active=probeRT;
                probeTexture.ReadPixels(new Rect(0,0,320,240),0,0);
                RenderTexture.active=previous;
                var file=i+"-"+step+".jpg";
                File.WriteAllBytes(Path.Combine(probeDir,file),probeTexture.EncodeToJPG(85));
                File.AppendAllText(Path.Combine(probeDir,"index.csv"),FormattableString.Invariant(
                    $"{file},{step},{start:R},{Time.realtimeSinceStartupAsDouble:R},{Time.unscaledDeltaTime:R}\n"));
            }
        }

        bool rendering;
        IEnumerator RenderClip(string path)
        {
            rendering=true;
            var clip=JsonUtility.FromJson<Clip>(File.ReadAllText(path));
            Select(clip.task);
            var dir=Arg("-frames",path+".frames");
            Directory.CreateDirectory(dir);
            var cam=view.camera;
            cam.cullingMask &= ~(1<<5);
            var rt=new RenderTexture(640,480,24);
            var tex=new Texture2D(640,480,TextureFormat.RGB24,false);
            cam.targetTexture=rt;
            yield return null;
            for(int i=0;i<clip.frames.Count;i++)
            {
                var st=clip.Before(i);
                view.Show(st);
                var tcp=State.PoseOf(st.tcp);
                foreach(string name in new[]{"overview","wrist"})
                {
                    bool wrist=name=="wrist";
                    var at=wrist?tcp.position+tcp.rotation*new Vector3(.045f,.055f,0):new Vector3(.16f,1.12f,-.9f);
                    var look=wrist?tcp.position+tcp.rotation*new Vector3(0,-.025f,0):new Vector3(0,.17f,.39f);
                    cam.fieldOfView=wrist?92:46;
                    cam.transform.SetPositionAndRotation(view.origin+at,Quaternion.LookRotation(look-at,wrist?tcp.rotation*Vector3.forward:Vector3.up));
                    cam.Render();RenderTexture.active=rt;
                    tex.ReadPixels(new Rect(0,0,640,480),0,0);tex.Apply();RenderTexture.active=null;
                    File.WriteAllBytes(Path.Combine(dir,name+i.ToString("D5")+".jpg"),tex.EncodeToJPG(92));
                }
                if(i%20==0)yield return null;
            }
            Debug.Log("STUDIO_RENDER_OK "+clip.frames.Count);
            Application.Quit();
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalRunner
    {
        DockCycle cycle;
        RailLibrary library;
        bool review,wasReview;
        Workbench bench;
        bool dock,xr,queueTeach,aligned,armed,grip,confirm,wasA,wasB,wasX,wasY,wasT,wasStick;
        string offline,hint="",strategy="";
        int railCount,reusedCount,station;
        TextMesh panel;
        Transform origin;
        readonly Clutch clutch=new Clutch();
        readonly List<XRInputSubsystem> inputs=new List<XRInputSubsystem>();
        Pose hand;
        float adjust;
        float truckDepth;
        PortalOrder.Route[] routes;
        bool viewReady => panel!=null;
        void ShowError(string reason)
        {
            var camera=new GameObject("XR error camera",typeof(Camera)).transform;
            camera.SetParent(transform,false);
            var label=new GameObject("Error",typeof(TextMesh)).GetComponent<TextMesh>();
            label.transform.SetParent(camera,false);
            label.transform.localPosition=Vector3.forward*1.5f;
            label.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.GetComponent<MeshRenderer>().sharedMaterial=label.font.material;
            label.fontSize=48;label.characterSize=.085f;label.anchor=TextAnchor.MiddleCenter;
            label.text=reason+"   /   Y  BACK";
        }
        string Dispatch()
        {
            if(routes==null || motion==null)return "";
            var job=motion.job;
            foreach(var row in routes)
                if(row.truck==job.truck && row.steps!=null)
                    foreach(var stop in row.steps)
                        if(stop.stop==job.stop)
                            return $"STOP {job.stop}   UNLOAD {stop.unload.Length} PALLETS   {stop.boxes} BOXES LEFT";
            return "";
        }
        public void OpenDock(Workbench owner,string endpoint,string id,bool deviceCheck=false)
        {
            dock=true;bench=owner;xr=Application.platform==RuntimePlatform.Android;
            var args=Environment.GetCommandLineArgs();
            bool smoke=deviceCheck || Array.IndexOf(args,"-gantry-check")>=0;
            paused=xr;speed=xr?2:6;
            try {library=smoke && !deviceCheck?new RailLibrary():RailLibrary.Read();}
            catch(Exception e){Fail(e.Message);return;}
            applicationFocus=true;
            Bind(endpoint,id,smoke);
        }
        bool applicationFocus, windowFocus=true;
        string blockedBy;
        float noticeUntil,missingSince=-1;
        void Notice(string message)
        {
            hint=message;noticeUntil=Time.unscaledTime+2.5f;
            Debug.Log("DOCK_TEACH "+message);
        }
        bool MissingHand()
        {
            // Freeze immediately. A transient invalid sample cannot move or confirm the robot.
            clutch.Release();confirm=false;accumulator=0;
            if(missingSince<0)missingSince=Time.unscaledTime;
            if(Time.unscaledTime-missingSince>.2f || !armed)
                return TrackingBlocked("WAKE RIGHT CONTROLLER");
            return true;
        }

        bool TrackingBlocked(string reason)
        {
            if(reason!=blockedBy)Debug.Log("DOCK_TRACKING_WAIT "+reason);
            blockedBy=reason;
            Disarm();
            hint=reason;
            DockStatus();
            return false;
        }
        void OnApplicationPause(bool sleep)
        {
            applicationFocus=!sleep;
            if(sleep && dock)Disarm();
        }
        void Disarm()
        {
            paused=true;armed=grip=confirm=false;accumulator=0;adjust=0;
            clutch.Release();
        }
        void PrepareDock(PortalOrder order)
        {
            Debug.Log($"DOCK_READY xr={xr} head={InputDevices.GetDeviceAtXRNode(XRNode.Head).name} count={order.count} strategy={order.strategy}");
            strategy=order.strategy=="底面优先"?"FOOTPRINT":order.strategy=="重件优先"?"MASS":order.strategy=="承载优先"?"SUPPORT":"WEB";
            routes=order.routes;
            truckDepth=order.vehicle.length*.001f;
            if(!xr)return;
            view.headset=true;
            origin=new GameObject("XR stage").transform;
            origin.SetParent(transform,false);
            view.Camera.transform.SetParent(origin,false);
            var text=new GameObject("Dock instructions");
            panel=text.AddComponent<TextMesh>();
            panel.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            panel.GetComponent<MeshRenderer>().sharedMaterial=panel.font.material;
            panel.fontSize=56;panel.characterSize=.072f;
            panel.anchor=TextAnchor.MiddleCenter;panel.alignment=TextAlignment.Center;
            panel.color=Color.white;
            var back=GameObject.CreatePrimitive(PrimitiveType.Cube);
            back.name="Status board";back.GetComponent<Collider>().enabled=false;
            back.transform.SetParent(panel.transform,false);
            back.transform.localScale=new Vector3(8.5f,1.83f,.03f);
            back.transform.localPosition=Vector3.forward*.06f;
            back.GetComponent<Renderer>().material.color=new Color(.015f,.05f,.09f);
            PositionStage();
            DockStatus();
        }
        void PositionStage()
        {
            // Change observation point only by explicit command. No automatic camera rides.
            origin.position=station==0?new Vector3(2.40f,0,-1.94f):
                station==1?new Vector3(.8f,0,-2.4f):new Vector3(-truckDepth*.5f-.4f,1.5f,-truckDepth*.78f);
            panel.transform.SetParent(origin,false);
            panel.transform.localPosition=new Vector3(0,1.73f,1.01f);
            panel.transform.localScale=Vector3.one*.133f;
        }
        void CloseDock()
        {
            if(bench)bench.gameObject.SetActive(true);
            gameObject.SetActive(false);
            Destroy(gameObject);
        }
        void SaveSkill(RailSkill value)
        {
            try {library.Save();hint="SAVED  "+value.carton;Debug.Log("DOCK_SKILL "+JsonUtility.ToJson(value));}
            catch(Exception e){hint="SESSION ONLY";Debug.LogWarning(e.Message);}
        }
        void Advance()
        {
            if(!dock){motion.Tick();return;}
            bool held=cycle.Active && cycle.feed.held;
            cycle.Advance();
            if(cycle.Active && !held && cycle.feed.held)
            {
                hint="SEALED / LIFT";
                Debug.Log("DOCK_SEALED "+cycle.feed.part.code);
            }
            if(cycle.Preview)
            {
                aligned=confirm=false;clutch.Release();noticeUntil=0;hint="ALIGNING";
                Debug.Log("DOCK_TEACH PREVIEW "+cycle.feed.part.code);
            }
        }
        void ToggleReview()
        {
            if(cycle==null || complete || fault!=null || cycle.Preview)return;
            review=cycle.review=!review;
            Debug.Log("DOCK_REVIEW "+review);
        }
        void Teach()
        {
            if(cycle==null || complete || fault!=null)return;
            if(cycle.Preview)
            {
                aligned=confirm=false;clutch.Release();noticeUntil=0;hint="RECENTER";
                return;
            }
            queueTeach=cycle.waiting=true;
            paused=false;
            Notice("NEXT R6 BOX");
        }
        void Guide()
        {
            if(xr && station!=0){confirm=false;clutch.Release();hint="X TO FEED VIEW";return;}
            var f=cycle.feed;
            Pose target=f.tcp;
            if(!aligned)
            {
                target=new Pose(f.Pick+Vector3.up*.09f,RailFeed.Facing);
                if(Vector3.Distance(target.position,f.tcp.position)<.0001f && Quaternion.Angle(target.rotation,f.tcp.rotation)<.1f)
                {aligned=true;clutch.Release();}
            }
            else if(!confirm && xr)
            {
                if(grip)
                {
                    target=clutch.Map(hand,f.tcp,.28f);
                    target.rotation=Quaternion.RotateTowards(RailFeed.Facing,target.rotation,12f);
                }
                else clutch.Release();
            }
            else if(!confirm)
            {
                float Axis(KeyCode a,KeyCode b)=>(Input.GetKey(a)?1:0)-(Input.GetKey(b)?1:0);
                target.position+=new Vector3(Axis(KeyCode.D,KeyCode.A),Axis(KeyCode.E,KeyCode.Q),Axis(KeyCode.W,KeyCode.S))*.001f;
                adjust=Axis(KeyCode.RightBracket,KeyCode.LeftBracket);
            }
            if(confirm && aligned)
            {
                clutch.Release();
                var result=cycle.Assist(xr?"vr":"desktop");
                hint="ALIGNING CUPS";
                if(result!=null){confirm=false;Notice(result=="B TO RECENTER"?result:result+" / B RESET");}
                else if(!cycle.Preview){confirm=queueTeach=false;Notice("TESTING GRIP");}
                return;
            }
            var gap=aligned?Mathf.Clamp(f.spacing+adjust*.0008f,.064f,.116f):Mathf.MoveTowards(f.spacing,.096f,.001f);
            var error=f.Guide(target,gap);
            if(error!=null)
            {
                confirm=false;clutch.Release();
                if(Time.unscaledTime>=noticeUntil)Notice(error+" / B RESET");
            }
            else if(Time.unscaledTime>=noticeUntil)
                hint=!aligned?"ALIGNING":f.AssistedTarget(out _,out _)?"TRIGGER TO TEST":"B TO RECENTER";
        }
        public static bool Button(bool wasDown,float value) => value>=(wasDown ? .22f : .48f);
        static bool ReadButton(InputDevice device,InputFeatureUsage<float> axis,InputFeatureUsage<bool> button,
            bool wasDown,out bool pressed)
        {
            bool digital=device.TryGetFeatureValue(button,out pressed);
            if(device.TryGetFeatureValue(axis,out float v) && v>=0 && v<=1)
            {
                pressed=pressed || Button(wasDown,v);
                return true;
            }
            return digital;
        }
        static bool PoseOf(InputDevice device,out Pose pose)
        {
            pose=Pose.identity;
            if(!device.isValid || !device.TryGetFeatureValue(CommonUsages.isTracked,out bool tracked) ||
                !tracked || !Rig.Pose(device,out var pos,out var rot))return false;
            pose=new Pose(pos,rot);return true;
        }
        bool DockInput()
        {
            if(!xr)
            {
                if(Input.GetKeyDown(KeyCode.Escape)){CloseDock();return true;}
                if(Input.GetKeyDown(KeyCode.P))paused=!paused;
                if(Input.GetKeyDown(KeyCode.T))Teach();
                if(Input.GetKeyDown(KeyCode.R))ToggleReview();
                if(!paused && cycle!=null && cycle.Preview && Input.GetKeyDown(KeyCode.Return))confirm=true;
                return false;
            }
            var left=InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            left.TryGetFeatureValue(CommonUsages.secondaryButton,out bool y);
            if(y && !wasY){CloseDock();return true;}wasY=y;
            if(!origin)return false;
            if(!applicationFocus || !windowFocus)return TrackingBlocked("APP PAUSED");
            if(!PoseOf(InputDevices.GetDeviceAtXRNode(XRNode.Head),out var head))
                return TrackingBlocked("HEAD TRACKING LOST");
            // Keep the headset view live when the right controller sleeps.
            SubsystemManager.GetInstances(inputs);
            bool floor=inputs.Exists(s=>s.running && (s.GetTrackingOriginMode()&TrackingOriginModeFlags.Floor)!=0);
            origin.localPosition=new Vector3(origin.localPosition.x,(station==2?1.5f:0)+(floor?0:1.55f),origin.localPosition.z);
            panel.transform.localPosition=new Vector3(0,floor?1.73f:.18f,1.01f);
            view.Camera.transform.localPosition=head.position;
            view.Camera.transform.localRotation=head.rotation;
            var right=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if(!PoseOf(right,out hand))return MissingHand();
            if(!ReadButton(right,CommonUsages.grip,CommonUsages.gripButton,grip,out bool g) ||
                !ReadButton(right,CommonUsages.trigger,CommonUsages.triggerButton,wasT,out bool t) ||
                !right.TryGetFeatureValue(CommonUsages.primaryButton,out bool a) ||
                !right.TryGetFeatureValue(CommonUsages.secondaryButton,out bool b))
                return MissingHand();
            if(missingSince>=0)
            {
                missingSince=-1;wasT=t;wasA=a;wasB=b;
                if(armed && (g || t || a || b))return TrackingBlocked("RELEASE RIGHT BUTTONS");
            }
            right.TryGetFeatureValue(CommonUsages.primary2DAxisClick,out bool reviewKey);
            if(!armed)
            {
                if(g || t || a || b)return TrackingBlocked("RELEASE RIGHT BUTTONS");
                blockedBy=null;
                armed=true;wasReview=reviewKey;wasA=wasB=wasT=false;hint="A TO START";
                Debug.Log("DOCK_TRACKING_READY head and right grip/trigger/A/B");
                return false;
            }
            left.TryGetFeatureValue(CommonUsages.primaryButton,out bool x);
            left.TryGetFeatureValue(CommonUsages.primary2DAxisClick,out bool stick);
            if(reviewKey && !wasReview && !g && !t)ToggleReview();
            wasReview=reviewKey;
            if(x && !wasX && !g)
            {
                station=(station+1)%3;PositionStage();confirm=false;clutch.Release();
            }
            if(stick && !wasStick)speed=speed==1?2:speed==2?8:speed==8?24:1;
            if(a && !wasA && !g)
            {
                if(status=="CONNECTION LOST")retry=true;
                else
                {
                    paused=!paused;clutch.Release();confirm=false;hint="";
                    Debug.Log(paused?"DOCK_PAUSE":"DOCK_RUN");
                }
            }
            if(b && !wasB && !g)Teach();
            grip=g;
            if(!g)clutch.Release();
            if(t && !wasT && station==0 && !paused && cycle!=null && cycle.Preview)
            {
                confirm=true;Debug.Log("DOCK_TRIGGER "+cycle.feed.part.code);
            }
            right.TryGetFeatureValue(CommonUsages.primary2DAxis,out var axis);
            adjust=Mathf.Abs(axis.x)>.35f?axis.x:0;
            wasA=a;wasB=b;wasX=x;wasT=t;wasStick=stick;
            return false;
        }
        string Description()
        {
            string state=cycle!=null && cycle.Active?"R6 "+cycle.feed.stage.ToString():motion?.phase;
            if(cycle!=null && cycle.Preview)
            {
                var f=cycle.feed;var d=(f.tcp.position-f.Pick)*1000;
                state=$"{f.part.code}   GAP {f.spacing*1000:F0}   LIFT {d.y:F0}   X {d.x:F0}   Z {d.z:F0} mm";
            }
            if(blockedBy!=null)return blockedBy;
            if(paused && xr)return "A RESUME   /   B TEACH NEXT R6";
            if(station==2 && cycle!=null && !cycle.Preview)return Dispatch();
            return $"{strategy}   {state}   {hint}";
        }
        void DockStatus()
        {
            if(!panel)return;
            string action,detail=$"{verified}/{total}   {speed}x    X VIEW    Y BACK";
            string control=review?"REVIEW ON    A PAUSE":"A PAUSE    B TEACH NEXT R6";
            if(fault!=null){action=fault;control="Y BACK";}
            else if(blockedBy!=null){action=blockedBy;control="RELEASE BUTTONS";}
            else if(status=="CONNECTION LOST"){action=status;control="A RETRY";}
            else if(complete)
            {
                action=status;
                control=$"R6 {railCount}    REUSED {reusedCount}";
            }
            else if(paused)
            {
                action="PAUSED    /    A RESUME";
                control=cycle!=null && cycle.Preview?"RELEASE GRIP FIRST":"B TEACH NEXT R6";
                if(cycle!=null && !cycle.Preview)detail="R STICK   REVIEW "+(review?"ON":"OFF")+"    Y BACK";
            }
            else if(cycle!=null && cycle.Preview)
            {
                action=hint;
                control=station!=0?"X TO FEED VIEW":review && !queueTeach?"NEW FIT    B RECENTER":"GRIP ADJUST    B RECENTER";
                var f=cycle.feed;
                detail=$"GAP {f.spacing*1000:F0}    LIFT {(f.tcp.position.y-f.Pick.y)*1000:F0} mm";
            }
            else if(station==2 && motion!=null && cycle!=null)
            {
                action=$"TRUCK {motion.job.truck}    STOP {motion.job.stop}";
                control=Dispatch().Replace(" PALLETS","").Replace(" BOXES LEFT"," LEFT");
            }
            else if(cycle!=null && cycle.Active)
                action="R6    "+cycle.feed.stage.ToString().ToUpperInvariant();
            else action=queueTeach?"WAITING FOR R6":motion?.phase??status;
            string content=action+"\n"+control+"\n"+detail;
            if(panel.text==content)return;
            panel.text=content;
            // Layout in mesh space so that the XR stage scale cannot shrink the labels twice.
            panel.characterSize=.08f;
            var size=panel.GetComponent<MeshRenderer>().localBounds.size;
            panel.characterSize*=Mathf.Min(1f,Mathf.Min(8f/Mathf.Max(.01f,size.x),1.65f/Mathf.Max(.01f,size.y)));
        }
        void DockGui()
        {
            GUILayout.BeginArea(new Rect(12,95,Screen.width-24,92),GUI.skin.box);
            GUILayout.Label(Description()+$"    R6 {railCount+(complete?0:cycle?.transfers??0)}    REUSE {reusedCount+(complete?0:cycle?.reuses??0)}");
            GUILayout.Label(Dispatch()+"    R  REVIEW "+(review?"ON":"OFF"));
            GUILayout.Label("T  TEACH NEXT R6    WASD  OFFSET    Q/E  LIFT    [ ]  SPACING    ENTER  TEST    ESC  BACK");
            GUILayout.EndArea();
        }
    }
}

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
        string offline,hint="";
        int railCount,reusedCount,station;
        TextMesh panel;
        Transform origin;
        readonly Clutch clutch=new Clutch();
        readonly List<XRInputSubsystem> inputs=new List<XRInputSubsystem>();
        Pose hand;
        float adjust;
        float truckDepth;
        bool viewReady => panel!=null;
        void ShowError(string reason)
        {
            var camera=new GameObject("XR error camera",typeof(Camera)).transform;
            camera.SetParent(transform,false);
            var label=new GameObject("Error",typeof(TextMesh)).GetComponent<TextMesh>();
            label.transform.SetParent(camera,false);
            label.transform.localPosition=Vector3.forward*1.5f;
            label.font=Resources.Load<Font>("DepotCN");
            label.GetComponent<MeshRenderer>().sharedMaterial=label.font.material;
            label.fontSize=48;label.characterSize=.085f;label.anchor=TextAnchor.MiddleCenter;
            label.text=reason=="ORDER UNAVAILABLE"?"订单连接失败    请检查电脑服务和 USB\nA 重读连接    B 离线练习    Y 返回":reason+"   /   Y 返回";
        }
        public void OpenDock(Workbench owner,string endpoint,string id,bool deviceCheck=false,bool laboratory=false)
        {
            dock=true;bench=owner;xr=Application.platform==RuntimePlatform.Android;
            var args=Environment.GetCommandLineArgs();
            bool smoke=deviceCheck || Array.IndexOf(args,"-gantry-check")>=0;
            labQueued=laboratory;
            paused=xr || laboratory;speed=xr?2:6;
            try {library=smoke && !deviceCheck?new RailLibrary():RailLibrary.Read();}
            catch(Exception e){Fail(e.Message);return;}
#if DEVELOPMENT_BUILD
            if(deviceCheck)CarryCheck.Run();
#endif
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
            clutch.Release();confirm=false;accumulator=0;ResetConsole();
            if(missingSince<0){missingSince=Time.unscaledTime;Debug.Log("DOCK_INPUT_GAP");}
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
            if(sleep && dock){Debug.Log("DOCK_SLEEP");Disarm();}
        }
        void Disarm()
        {
            sampleFrames=0;sampleTime=0;
            trialRunning=false;
            paused=true;armed=grip=confirm=false;accumulator=0;adjust=0;
            reviewGrip=false;
            ResetConsole();
            clutch.Release();
        }
        void PrepareDock(PortalOrder order)
        {
            Debug.Log($"DOCK_READY xr={xr} head={InputDevices.GetDeviceAtXRNode(XRNode.Head).name} count={order.count} strategy={order.strategy}");
            truckDepth=order.vehicle.length*.001f;
            SetupConsole();
            if(!xr)return;
            view.headset=true;
            origin=new GameObject("XR stage").transform;
            origin.SetParent(transform,false);
            view.Camera.transform.SetParent(origin,false);
            var text=new GameObject("Dock instructions");
            panel=text.AddComponent<TextMesh>();
            panel.font=chinese;
            panel.GetComponent<MeshRenderer>().sharedMaterial=panel.font.material;
            panel.fontSize=56;panel.characterSize=.072f;
            panel.anchor=TextAnchor.MiddleCenter;panel.alignment=TextAlignment.Center;
            panel.color=new Color(.055f,.14f,.27f);
            var back=GameObject.CreatePrimitive(PrimitiveType.Cube);
            back.name="Status board";back.GetComponent<Collider>().enabled=false;
            back.transform.SetParent(panel.transform,false);
            back.transform.localScale=new Vector3(8.5f,1.83f,.03f);
            back.transform.localPosition=Vector3.forward*.06f;
            back.GetComponent<Renderer>().material=whitePanel;
            PositionStage();
            DockStatus();
        }
        void PositionStage()
        {
            // Change observation point only by explicit command. No automatic camera rides.
            origin.position=station==3?PortalView.Table+new Vector3(0,-1.02f,-1.17f):
                station==4?PortalView.TruckEye:station==0?new Vector3(2.40f,0,-1.94f):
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
            try {library.Save();hint="SAVED  "+value.carton;Debug.Log($"DOCK_SKILL {value.carton} source={value.source} points={value.carry?.Length}");}
            catch(Exception e){hint="SESSION ONLY";Debug.LogWarning(e.Message);}
        }
        void Advance()
        {
            motion.job.started=true;
            if(!dock){motion.Tick();return;}
            bool held=cycle.Active && cycle.feed.held;
            bool wasHeld=cycle.RouteHold;
            cycle.Advance();
            gateNext=cycle.gateQueued;sample=cycle.nextCase;
            if(!wasHeld && cycle.RouteHold)
            {
                routeHeight=cycle.feed.clearance;routeSide=0;
                routeReason=cycle.feed.ValidateRoute(routeHeight,routeSide);
                clutch.Release();confirm=false;routeDrag=false;Pulse(.65f);
            }
            if(cycle.Active && !held && cycle.feed.held)
            {
                if(cycle.Carrying)
                {
                    clutch.Release();carryError=null;grip=false;confirm=false;accumulator=1;
                    Debug.Log("DOCK_CARRY_START "+cycle.feed.part.code);
                }
                hint="SEALED / LIFT";Pulse(.35f);
                Debug.Log("DOCK_SEALED "+cycle.feed.part.code);
            }
            if(cycle.Preview)
            {
                if(cycle.lane!=0)queueTeach=true;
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
            if(cycle==null || complete || fault!=null || cycle.RouteHold || cycle.Carrying)return;
            labQueued=false;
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
                var home=f.Pick+Vector3.up*.09f;
                if(f.part.training==CartonCase.Offset)home.x-=.036f;
                target=new Pose(home,RailFeed.Facing);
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
                cycle.manual=offline=="DockPractice" || queueTeach;
                var result=cycle.Assist(xr?"vr":"desktop");
                hint="ALIGNING CUPS";
                if(result!=null){confirm=false;Notice(result=="B TO RECENTER"?result:result+" / B RESET");}
                else if(!cycle.Preview){confirm=queueTeach=false;Notice("TESTING GRIP");}
                return;
            }
            var gap=aligned?Mathf.Clamp(f.spacing+adjust*.0008f,.064f,.116f):Mathf.MoveTowards(f.spacing,.096f,.001f);
            if(aligned)target=f.BoundGuide(target);
            var error=f.Guide(target,gap);
            if(error!=null)
            {
                confirm=false;clutch.Release();
                if(Time.unscaledTime>=noticeUntil)Notice(error+" / B RESET");
            }
            else if(Time.unscaledTime>=noticeUntil)
                hint=!aligned?"ALIGNING":f.AssistedTarget(out _,out _)?"TRIGGER TO TEST":"B TO RECENTER";
        }
        string carryError;
        void DriveCarry()
        {
            if(station!=0 || (xr && !grip)){clutch.Release();return;}
            var f=cycle.feed;
            var p=f.CarryPoint;
            Vector3 target;
            if(xr)
            {
                var scaled=new Pose(Vector3.Scale(hand.position,new Vector3(.35f,1,3.6f)),hand.rotation);
                target=clutch.Map(scaled,new Pose(p,Quaternion.identity)).position;
            }
            else
            {
                float Axis(KeyCode a,KeyCode b)=>(Input.GetKey(a)?1:0)-(Input.GetKey(b)?1:0);
                target=p+new Vector3(Axis(KeyCode.D,KeyCode.A)*.003f,Axis(KeyCode.E,KeyCode.Q)*.005f,
                    Axis(KeyCode.W,KeyCode.S)*.013f);
            }
            if(target==p)return;
            string err=cycle.Drag(target);
            if(err!=null && target.y>p.y+.001f)
                err=cycle.Drag(new Vector3(p.x,target.y,p.z));
            if(err!=null && err!=carryError){Pulse(.6f);Debug.Log("DOCK_CARRY_STOP "+err);}
            carryError=err;
        }
        void TryDrop()
        {
            carryError=cycle.Drop();
            Pulse(carryError==null?.3f:.7f);
            if(carryError==null){clutch.Release();grip=false;Debug.Log("DOCK_LAND "+cycle.feed.part.code);}
            else Debug.Log("DOCK_DROP_REFUSED "+carryError);
        }
        public static bool ResumeSample(bool priorGrip,bool g,bool t,bool a,bool b) =>
            (!g || priorGrip) && !t && !a && !b;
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
                if(Input.GetKeyDown(KeyCode.Escape)){if(direct!=null)LeaveTrial();else if(labOpen)LeaveLab();else CloseDock();return true;}
                if(view==null || cycle==null)return false;
                if(DesktopConsole())return false;
                if(Input.GetKeyDown(KeyCode.P))paused=!paused;
                if(Input.GetKeyDown(KeyCode.T))Teach();
                if(Input.GetKeyDown(KeyCode.R))ToggleReview();
                if(!paused && Input.GetKeyDown(KeyCode.Return))
                {
                    if(cycle.Carrying)TryDrop();
                    else if(cycle.Preview)confirm=true;
                }
                return false;
            }
            var left=InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            left.TryGetFeatureValue(CommonUsages.secondaryButton,out bool y);
            if(y && !wasY){CloseDock();return true;}wasY=y;
            if(!origin)
            {
                if(fault=="ORDER UNAVAILABLE" && bench)
                {
                    var controls=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                    if(controls.TryGetFeatureValue(CommonUsages.primaryButton,out bool again) &&
                       controls.TryGetFeatureValue(CommonUsages.secondaryButton,out bool practice))
                    {
                        if(armed && again!=practice)
                        {
                            CloseDock();
                            if(practice)bench.OpenDock("practice");else bench.ReloadDock();
                            return true;
                        }
                        armed=!again && !practice;
                    }
                }
                return false;
            }
            if(!applicationFocus || !windowFocus)return TrackingBlocked("APP PAUSED");
            if(!PoseOf(InputDevices.GetDeviceAtXRNode(XRNode.Head),out var head))
                return TrackingBlocked("HEAD TRACKING LOST");
            // Keep the headset view live when the right controller sleeps.
            SubsystemManager.GetInstances(inputs);
            bool floor=inputs.Exists(s=>s.running && (s.GetTrackingOriginMode()&TrackingOriginModeFlags.Floor)!=0);
            origin.localPosition=new Vector3(origin.localPosition.x,(direct!=null?seatHeight:station==2?1.5f:0)+(floor?0:1.55f),origin.localPosition.z);
            panel.transform.localPosition=new Vector3(0,direct!=null?head.position.y+.14f:floor?1.73f:.18f,1.01f);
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
                Debug.Log($"DOCK_REACQUIRED ms={(Time.unscaledTime-missingSince)*1000:F0}");
                missingSince=-1;wasT=t;wasA=a;wasB=b;
                // A brief gap cancels the old reference. Re-grip at the current pose, never apply a stale delta.
                if(armed && !ResumeSample(grip,g,t,a,b))return TrackingBlocked("RELEASE RIGHT BUTTONS");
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
            if(ConsoleInput(left,right,g,t,a,b,x,reviewKey && !wasReview))
            {
                if(direct!=null)grip=g;
                wasReview=reviewKey;wasA=a;wasB=b;wasX=x;wasT=t;wasStick=stick;
                return false;
            }
            if(reviewKey && !wasReview && !g && !t)ToggleReview();
            wasReview=reviewKey;
            if(x && !wasX && !g)
            {
                Go((station+1)%3);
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
            if(t && !wasT && station==0 && !paused && cycle!=null && cycle.Carrying && !g)TryDrop();
            if(t && !wasT && station==0 && !paused && cycle!=null && cycle.Preview)
            {
                confirm=true;Debug.Log("DOCK_TRIGGER "+cycle.feed.part.code);
            }
            right.TryGetFeatureValue(CommonUsages.primary2DAxis,out var axis);
            adjust=Mathf.Abs(axis.x)>.35f?axis.x:0;
            wasA=a;wasB=b;wasX=x;wasT=t;wasStick=stick;
            return false;
        }
        void DockStatus()
        {
            if(board && motion!=null)UpdateBoard();
            if(!panel)return;
            string content=PanelText();
            if(panel.text==content)return;
            panel.text=content;
            // Layout in mesh space so that the XR stage scale cannot shrink the labels twice.
            panel.characterSize=.08f;
            var size=panel.GetComponent<MeshRenderer>().localBounds.size;
            panel.characterSize*=Mathf.Min(1f,Mathf.Min(8f/Mathf.Max(.01f,size.x),1.65f/Mathf.Max(.01f,size.y)));
        }
    }
}

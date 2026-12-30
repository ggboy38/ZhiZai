using System;
using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalRunner : MonoBehaviour
    {
        PortalMotion motion;
        PortalView view;
        string photo;
        bool captured,capturing,railPhoto;
        string url,key,status="CONNECTING",fault;
        bool check,paused,retry,running,complete;
        int verified,total,speed=12;
        bool labQueued,labOpen;
        int lane;
        RailSkill labPlan;
        float accumulator;
        public void Bind(string endpoint,string id,bool automatic)
        {
            check=automatic;
            if(dock && (id=="practice" || id=="fleet"))
            {
                offline=id=="fleet"?"DockFleet":"DockPractice";
                StartCoroutine(Load());
                return;
            }
            var args=Environment.GetCommandLineArgs();
            int pi=Array.IndexOf(args,"-gantry-photo");
            if(!check && pi>=0 && pi+1<args.Length)
            {
                photo=args[pi+1];Application.runInBackground=true;speed=24;
            }
            key=id;
            if(!Regex.IsMatch(id,"^[a-f0-9]{64}$") || !Uri.TryCreate(endpoint,UriKind.Absolute,out var host)
                || (host.Scheme!="http" && host.Scheme!="https") || host.UserInfo!="")
            {Fail("BAD ENDPOINT");return;}
            url=host.GetLeftPart(UriPartial.Authority)+"/api/v2/plans/"+id+"/gantry";
            StartCoroutine(Load());
        }

        void Fail(string reason)
        {
            running=false;fault=reason;
            if(xr && !viewReady)ShowError(reason);
            Debug.LogError("PORTAL_FAILED "+reason);
            if(check || photo!=null)Application.Quit(8);
        }

        IEnumerator Load()
        {
            PortalOrder order;
            string payload;
            if(offline!=null)payload=Resources.Load<TextAsset>(offline).text;
            else using(var request=UnityWebRequest.Get(url))
            {
                request.timeout=xr && dock && !check?7:45;
                yield return request.SendWebRequest();
                if(request.result!=UnityWebRequest.Result.Success){Fail("ORDER UNAVAILABLE");yield break;}
                payload=request.downloadHandler.text;
            }
            try
            {
                    order=JsonUtility.FromJson<PortalOrder>(payload);
                    if(offline==null && order.requested==key && !string.IsNullOrEmpty(order.id) &&
                       Regex.IsMatch(order.id,"^[a-f0-9]{64}$"))
                    {
                        url=url.Replace("/"+key+"/","/"+order.id+"/");key=order.id;
                    }
                    if((offline==null && order.id!=key) || order.count<1 || order.count>500 || order.jobs.Length==0)
                        throw new FormatException("BAD PLAN");
                    total=order.count;
                    lane=offline!=null && labQueued?2:order.feed_lane;
                    LabRoute.Gate(lane);
                    if(lane!=0 && !dock)throw new InvalidOperationException("USE DOCK FOR R6 ORDER");
                    if(check)PortalMotion.CheckInterlock(order);
                    if(dock && offline==null)Debug.Log($"DOCK_ORDER id={key} count={total} check={check}");
                    if(!check)view=new PortalView(transform,order,dock);
                    if(dock && !check)PrepareDock(order);
            }
            catch(Exception ex){Fail(ex.Message);yield break;}
            for(int i=0;i<order.jobs.Length;i++)
            {
                var j=order.jobs[i];
                status=$"TRUCK {j.truck}   /   {j.pallet}    {i+1} of {order.jobs.Length}";
                try
                {
                    motion=new PortalMotion(order,i);
                    if(dock)
                    {
                        cycle=new DockCycle(motion,library){waiting=queueTeach,review=review,save=SaveSkill,gateQueued=gateNext,nextCase=sample,lane=lane};
                        if(view!=null)view.cycle=cycle;
                        status+=$"  STOP {j.stop}";
                    }
                    view?.StartJob(j);
                    if(j.done)
                    {
                        view?.Restore(j);
                        if(dock)Debug.Log("DOCK_RESTORE "+j.pallet);
                        verified+=j.items.Length;
                        continue;
                    }
                    running=true;
                    if(i==0 && dock && !check && !xr && offline=="DockPractice" && Array.IndexOf(Environment.GetCommandLineArgs(),"-vr-practice")>=0)Trial(4);
                    else if(i==0 && dock && !check && !xr && offline!=null &&
                        Array.IndexOf(Environment.GetCommandLineArgs(),"-direct-bay")>=0)Trial(Array.IndexOf(Environment.GetCommandLineArgs(),"-full-bay")>=0?3:0);
                    if(dock && !check && labQueued && cycle.CanInspect)EnterLab();
                    if(check)
                    {
                        while(!motion.docked)
                        {
                            Advance();
                            if(dock && (cycle.blocked || cycle.Preview || cycle.RouteHold))
                                throw new InvalidOperationException("FEED NEEDS REVIEW "+motion.job.items[motion.index].code);
                        }
                        running=false;
                    }
                }
                catch(Exception ex){Fail(j.pallet+" "+ex.Message);yield break;}
                while(running)yield return null;
                if(fault!=null)yield break;
                var body=Encoding.UTF8.GetBytes(JsonUtility.ToJson(motion.report));
                status=j.pallet+"    VERIFYING";
                while(offline==null)
                {
                    using(var req=new UnityWebRequest(url+"/"+j.pallet,"POST"))
                    {
                        req.uploadHandler=new UploadHandlerRaw(body);
                        req.downloadHandler=new DownloadHandlerBuffer();
                        req.SetRequestHeader("Content-Type","application/json");
                        req.timeout=20;
                        yield return req.SendWebRequest();
                        if(req.result==UnityWebRequest.Result.Success)break;
                        if(check || (req.responseCode>=400 && req.responseCode<500))
                        { Fail("RECEIPT "+req.responseCode);yield break; }
                    }
                    status="CONNECTION LOST";retry=false;
                    while(!retry)yield return null;
                }
                j.done=true;
                verified+=j.items.Length;
                if(dock)
                {
                    railCount+=cycle.transfers;reusedCount+=cycle.reuses;
                    Debug.Log($"DOCK_RESULT rail={railCount} reuse={reusedCount} offline={offline!=null} pallet={j.pallet} lane={lane} detours={cycle.detours}");
                }
                Debug.Log($"PORTAL_RECEIPT {j.pallet} truck={j.truck} ticks={motion.report.values.Count} boxes={j.items.Length} verified={verified} dx={j.dx} detours={j.detours}");
                if(photo!=null && (i==5 || i==order.jobs.Length-1))
                {
                    view.Frame(2);view.Draw(motion,true);
                    yield return Capture(photo+"-truck.png");
                    Application.Quit(0);yield break;
                }
                if(!check)yield return new WaitForSecondsRealtime(.45f);
            }
            if(verified!=total){Fail("COUNT MISMATCH");yield break;}
            complete=true;labQueued=false;status="ALL TRUCKS LOADED";
            Debug.Log($"PORTAL_END {verified}/{total}");
            if(check)Application.Quit(0);
        }

        IEnumerator Capture(string file)
        {
            capturing=true;
            yield return new WaitForEndOfFrame();
            try{view.Capture(file);}
            catch(Exception e){Fail(e.Message);}
            capturing=false;
        }

        void OnApplicationFocus(bool focus)
        {
            windowFocus=focus;
            if(!focus && running && !check && photo==null)
            {
                if(xr)Disarm();
                else {paused=true;trialRunning=false;}
            }
        }
        void Update()
        {
            if(check)return;
            if(dock && DockInput())return;
            if(view==null || fault!=null)return;
            if(!dock && Input.GetKeyDown(KeyCode.P))paused=!paused;
            try
            {
                if(direct!=null){DrawTrial();return;}
                if(running && !paused && !capturing)
                {
                    accumulator+=Mathf.Min(.1f,Time.unscaledDeltaTime)*30*(cycle!=null && (cycle.Preview || cycle.Carrying)?1:speed);
                    while(accumulator>=1 && !motion.docked)
                    {
                        if(cycle!=null && labQueued && cycle.CanInspect){EnterLab();break;}
                        if(cycle!=null && cycle.RouteHold){accumulator=0;break;}
                        if(cycle!=null && cycle.Carrying){DriveCarry();accumulator=0;break;}
                        if(cycle!=null && cycle.Preview){Guide();accumulator=0;break;}
                        Advance();accumulator--;
                        if(cycle!=null && cycle.blocked){EnterLab();break;}
                    }
                    if(motion.docked){running=false;accumulator=0;}
                }
                if(motion!=null)view.Draw(motion,complete);
                if(dock)
                {
                    if(cycle!=null && cycle.RouteHold)view.PreviewRoute(routeHeight,routeSide,routeReason==null);
                    DockStatus();
                }
                if(dock && photo!=null && !railPhoto && cycle.Active && cycle.feed.held && cycle.feed.slide>-.4f)
                {
                    railPhoto=true;view.Frame(3);view.Draw(motion,false);
                    StartCoroutine(Capture(photo+"-rail.png"));
                }
                if(photo!=null && !captured && motion!=null && motion.held &&
                    motion.index>=motion.job.items.Length/2 && motion.X<1350)
                {
                    captured=true;
                    if(dock){view.Frame(0);view.Draw(motion,false);}
                    StartCoroutine(Capture(photo+".png"));
                }
            }
            catch(Exception ex){Fail(ex.Message);if(dock)DockStatus();}
        }

        void OnGUI()
        {
            if(check || xr)return;
            if(dock && cycle!=null && view!=null){ChineseGui();return;}
            GUILayout.BeginArea(new Rect(12,12,Screen.width-24,78),GUI.skin.box);
            GUILayout.Label($"   ZHIZAI    /    GANTRY     |     {verified} / {total} VERIFIED     |     {status}    {fault}    {(paused?"PAUSED":"")}");
            if(motion!=null && running)
                GUILayout.Label($"   {motion.phase}    {motion.index}/{motion.job.items.Length}     X {motion.X:F1}    Y {motion.Y:F1}    Z {motion.Z:F1} mm     YAW {motion.Angle:F1} deg    VACUUM {(motion.held?"ON":"OFF")}    DEPTH {-motion.Depth:F0} mm");
            GUILayout.EndArea();
            GUILayout.BeginArea(new Rect(12,Screen.height-60,Screen.width-24,50),GUI.skin.box);
            GUILayout.BeginHorizontal();
            if(running && GUILayout.Button(paused?"RESUME":"PAUSE",GUILayout.Height(32)))paused=!paused;
            if(status=="CONNECTION LOST" && GUILayout.Button("RETRY"))retry=true;
            if(GUILayout.Button($"SPEED {speed}x",GUILayout.Height(32)))speed=speed==1?4:speed==4?12:speed==12?32:1;
            if(view!=null && GUILayout.Button("CAMERA  /  C",GUILayout.Height(32)))view.Next();
            if(GUILayout.Button("EXIT",GUILayout.Height(32))){if(dock)CloseDock();else Application.Quit();}
            GUILayout.EndHorizontal();GUILayout.EndArea();
        }
    }
}

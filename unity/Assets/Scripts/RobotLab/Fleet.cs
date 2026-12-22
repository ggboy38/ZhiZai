using System;
using System.Collections;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace ZhiZai.Robotics
{
    public sealed partial class RobotLab
    {
        [Serializable] sealed class OrderQueue
        {
            public string id;
            public int count;
            public string[] manual;
            public PalletJob[] batches;
        }
        [Serializable] sealed class PalletJob
        {
            public string pallet;
            public PlanSnapshot snapshot;
            public Batch batch;
            public bool done;
        }
        bool fleet,fast,retry;
        string progress="LOADING";
        int completed,total;
        int stepsPerTick=4;
        string fault;

        void FleetPanel()
        {
            GUILayout.BeginArea(new Rect(0,Screen.height-84,Screen.width,84),GUI.skin.box);
            GUILayout.Label($"   BULK     {completed} / {total} boxes verified     {progress}    {fault}");
            GUILayout.BeginHorizontal();
            if(fault=="UPLOAD FAILED" && GUILayout.Button("RETRY UPLOAD"))retry=true;
            if(valid && !busy)
                foreach(var k in new[]{"PAUSE","TAKE","STOP"})
                    if(GUILayout.Button(k,GUILayout.Height(28)))Button(k);
            if(valid && !busy && sim.phase==Phase.Auto &&
                GUILayout.Button("SPEED "+stepsPerTick+"x",GUILayout.Height(28)))
                stepsPerTick=stepsPerTick==1 ? 4 : stepsPerTick==4 ? 12 : 1;
            if(GUILayout.Button("EXIT",GUILayout.Height(28)))Application.Quit();
            GUILayout.EndHorizontal();
            GUILayout.Label("   F: follow    Right mouse: orbit    Wheel: zoom    TAKE: keyboard takeover    SPACE: grip");
            GUILayout.EndArea();
        }

        void FleetFailure(string reason)
        {
            fault=reason;busy=true;
            Debug.LogError("BULK_FAILED "+progress+" "+reason);
            if(fast)Application.Quit(9);
        }

        IEnumerator Fleet(string key)
        {
            if(url==null || !Regex.IsMatch(key,"^[a-f0-9]{64}$"))
            { FleetFailure("INVALID PLAN");yield break; }
            OrderQueue order;
            using(var req=UnityWebRequest.Get(url+"/api/v2/plans/"+key+"/queue"))
            {
                req.timeout=15;yield return req.SendWebRequest();
                if(req.result!=UnityWebRequest.Result.Success)
                {FleetFailure("PLAN UNAVAILABLE");yield break;}
                try
                {
                    order=JsonUtility.FromJson<OrderQueue>(req.downloadHandler.text);
                    if(order.id!=key || order.batches==null || order.manual==null ||
                        order.count<1 || order.count>500)throw new FormatException("BAD ORDER");
                }
                catch(Exception e){FleetFailure(e.Message);yield break;}
            }
            total=order.count;
            if(fast)RobotTest.Basics();
            int n=0;
            foreach(var j in order.batches)
            {
                progress=$"{j.pallet}   {++n}/{order.batches.Length}";
                try
                {
                    plan=j.batch.plan_id;
                    if(!Regex.IsMatch(plan,"^[a-f0-9]{64}$"))throw new FormatException("BAD KEY");
                    batch=Batch.Parse(JsonUtility.ToJson(j.batch),plan);
                    snapshot=j.snapshot;
                    if(j.done){completed+=batch.targets.Length;continue;}
                    Switch("stack");sim.finished=null;
                }
                catch(Exception e){FleetFailure(e.Message);yield break;}
                // Each pallet is a separate simulation. Swap out the completed tray only after its receipt.
                busy=true;message="NEW TRAY";Draw();
                if(!fast)yield return new WaitForSecondsRealtime(1);
                if(!fast)while(!Application.isFocused)yield return null;
                busy=false;StartAuto(true);
                while(sim.running || sim.phase==Phase.Paused || sim.phase==Phase.Assist)
                {
                    if(fast)
                    {
                        if(sim.phase!=Phase.Auto){FleetFailure(sim.status);yield break;}
                        AutoStep();
                    }
                    else yield return null;
                }
                if(sim.phase!=Phase.Success){FleetFailure(sim.status);yield break;}
                busy=true;
                var record=JsonUtility.ToJson(sim.clip);
                if(fast) RobotTest.VerifyClip(sim,sim.clip);
                do
                {
                    retry=false;fault=null;uploaded=false;
                    yield return Post("tasks/"+TaskKey+"/demonstrations",record,ok=>uploaded=ok);
                    if(!uploaded)
                    {
                        if(fast){FleetFailure("UPLOAD FAILED");yield break;}
                        fault="UPLOAD FAILED";
                        while(!retry)yield return null;
                    }
                }while(!uploaded);
                completed+=batch.targets.Length;
                Debug.Log($"BULK_RECEIPT {j.pallet} placed={batch.targets.Length} steps={sim.ticks} total={completed}");
            }
            busy=true;
            progress=completed==total && order.manual.Length==0 ? "SIMULATION COMPLETE" :
                $"REVIEW {order.manual.Length} MANUAL TRAYS";
            message=progress;Draw();
            Debug.Log($"BULK_END {completed}/{total} {progress}");
            if(fast)Application.Quit(completed==total?0:10);
        }
    }
}

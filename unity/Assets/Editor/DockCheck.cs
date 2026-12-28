using System;
using UnityEngine;
using ZhiZai.Robotics;

public static class DockCheck
{
    static void Require(bool ok,string msg){if(!ok)throw new Exception("RAIL_FAIL "+msg);}
    // Editor evidence uses actual intermediate ticks, never Restore or authored box poses.
    public static void FirstTruck()
    {
        var order=JsonUtility.FromJson<PortalOrder>(Resources.Load<TextAsset>("DockFleet").text);
        var root=new GameObject("First truck inspection");
        try
        {
            var view=new PortalView(root.transform,order,true);
            int boxes=0,trays=0;
            for(int i=0;i<order.jobs.Length && order.jobs[i].truck==1;i++)
            {
                var portal=new PortalMotion(order,i);
                view.StartJob(portal.job);
                view.cycle=new DockCycle(portal);
                while(!portal.docked)view.cycle.Advance();
                view.Frame(2);
                view.Draw(portal,true);
                boxes+=portal.index;trays++;
            }
            Require(trays==14 && boxes==133,"truck load");
            view.Capture("dist/FirstTruck.png");
            Debug.Log("RAIL_TRUCK_OK pallets=14 boxes=133");
        }
        finally{UnityEngine.Object.DestroyImmediate(root);}
    }

    public static void Run()
    {
        CarryCheck.Run();
        var baseline=new RailLibrary();
        foreach(string name in new[]{"DockPractice","DockFleet"})
        {
            var order=JsonUtility.FromJson<PortalOrder>(Resources.Load<TextAsset>(name).text);
            var first=order.jobs[0].items[0];
            var desk=new GameObject("Review checks");
            try
            {
                var view=new PortalView(desk.transform,order,true){headset=true};
                if(name=="DockPractice")
                {
                    var motion=new PortalMotion(order,0);
                    view.cycle=new DockCycle(motion);
                    view.StartJob(motion.job);
                    for(int lane=0;lane<=3;lane++)
                    {
                        var plan=LabRoute.Find(first,baseline,lane);
                        view.ShowLab(first,lane,plan);
                        view.Draw(motion,false);
                        view.HideLab();
                        Require(motion.report.values.Count==0,"inspection moved");
                    }
                    Debug.Log("LAB_VIEW_OK 4 lanes");
                }
                view.Review(3);
                for(int i=0;i<order.routes.Length;i++)
                {
                    Require(view.Stop.stop==0 && view.Stop.boxes>0,"bad dispatch");
                    for(int k=1;k<view.Route.steps.Length;k++)view.Review(3,0,1,true);
                    Require(view.Stop.boxes==0,"unload");
                    view.Review(4);
                    view.Review(3,1);
                }
                Require(view.truckPage==0,"truck cycle");
                Debug.Log("DESK_OK "+name);
            }
            finally{UnityEngine.Object.DestroyImmediate(desk);}
            if(name=="DockPractice")
            {
                var rig=new RailFeed(first);
                var root=new GameObject("Dock mesh validation");
                try
                {
                    var model=new DockModel(root.transform,order.vehicle);
                    model.Draw(rig);
                    Require(Vector3.Distance(model.tcp.position,rig.tcp.position)<.0001f,"mesh TCP");
                }
                finally{UnityEngine.Object.DestroyImmediate(root);}
                var target=new Pose(rig.Pick+Vector3.up*.09f,RailFeed.Facing);
                for(int i=0;i<90;i++)Require(rig.Guide(target,.11f)==null,"guide");
                var skill=rig.Record("desktop");
                baseline.Learn(skill);
                Require(skill!=null && RailFeed.Probe(first,skill),"teach");
                Require(!RailFeed.Seals(first,0,.023f,.1f),"seam");
                rig.Begin();
                while(!rig.held)Require(rig.Step()==null,"pickup");
                rig.obstruction=new Bounds(rig.Center,Vector3.one*.08f);
                var prior=rig.tcp.position;
                Require(rig.Step()!=null && rig.held && prior==rig.tcp.position,"collision rollback");
                var guided=new DockCycle(new PortalMotion(order,0)){waiting=true};
                guided.Advance();
                Require(guided.Preview && guided.portal.report.values.Count==0,"guide interlock");
                for(int i=0;i<90;i++)Require(guided.feed.Guide(target,.11f)==null,"manual guide");
                int saved=0;
                guided.save=s=>saved++;
                Require(PortalRunner.Button(false,.55f) && PortalRunner.Button(true,.31f) &&
                    !PortalRunner.Button(false,.31f) && !PortalRunner.Button(true,.1f),"button hysteresis");
                var shifted=new Pose(target.position+new Vector3(.01f,-.025f,.026f),
                    Quaternion.Euler(10,0,0)*RailFeed.Facing);
                for(int i=0;i<12;i++)Require(guided.feed.Guide(shifted,.065f)==null,"offset guide");
                Require(guided.Confirm("desktop")!=null,"unsafe raw grasp");
                for(int i=0;i<40 && guided.Preview;i++)
                {
                    var pos=guided.feed.tcp.position;
                    Require(guided.Assist("desktop")==null,"assisted guide");
                    Require(Vector3.Distance(pos,guided.feed.tcp.position)<=.00601f && !guided.feed.held,"no jump");
                }
                Require(!guided.Preview && saved==0,"early learn");
                while(guided.Active)guided.Advance();
                Require(saved==1 && guided.portal.report.values.Count==0,"commit on retreat");
                var library=new RailLibrary();
                var interrupted=new DockCycle(new PortalMotion(order,0),library){gateQueued=true};
                for(int t=0;t<150 && !interrupted.RouteHold;t++)interrupted.Advance();
                Require(interrupted.RouteHold && interrupted.feed.held,"gate did not stop load");
                var hold=interrupted.feed.tcp.position;
                Require(interrupted.ResumeRoute(.10f,0,"desktop")!=null,"low path accepted");
                interrupted.Advance();
                Require(interrupted.feed.tcp.position==hold && library.items.Count==0,"held pose moved");
                Require(interrupted.ResumeRoute(.15f,.01f,"desktop")==null,"valid detour rejected");
                while(interrupted.Active)interrupted.Advance();
                Require(library.items.Count==1 && interrupted.transfers==1,"detour uncommitted");
                var again=new DockCycle(new PortalMotion(order,0),library){gateQueued=true};
                again.Advance();
                for(int i=0;i<600 && again.Active && !again.RouteHold;i++)again.Advance();
                Require(again.transfers==1 && again.reuses==1,"gate route reuse");
                Debug.Log("GATE_OK blocked / rejected / rerouted / reused");
                foreach(var sample in new[]{CartonCase.Weighted,CartonCase.Offset,CartonCase.WideTape,CartonCase.Fragile})
                {
                    var run=new DockCycle(new PortalMotion(order,0),baseline){nextCase=sample};
                    run.Advance();
                    var arm=run.feed;
                    Require(run.Preview && baseline.Match(arm.part)==null,"training isolation");
                    var pos=target;
                    for(int i=0;i<70;i++)Require(arm.Guide(pos,.096f)==null,"initial pose");
                    if(sample!=CartonCase.Fragile)Require(!arm.AssistedTarget(out _,out _),"incorrect pose");
                    pos.position=arm.Pick+Vector3.up*.09f;
                    if(sample==CartonCase.Weighted)pos.position.x+=arm.part.FeedLength*.000054f;
                    for(int i=0;i<30;i++)Require(arm.Guide(pos,.11f)==null,"new pose");
                    Require(run.Assist("desktop")==null && !run.Preview,"manual case failed");
                    for(int i=0;i<700 && run.Active;i++)run.Advance();
                    Require(run.transfers==1 && baseline.Match(arm.part)!=null,"handoff");
                    Debug.Log("CASE_OK "+sample);
                }
                var tooHeavy=new PortalOrder.Item{length=490,width=380,height=190,grams=6001};
                Require(!RailFeed.Accepts(tooHeavy) && !skill.Fits(tooHeavy),"load limit");
                int height=order.vehicle.door_height;
                order.vehicle.door_height=150;
                bool stop=false;
                try{new PortalMotion(order,0);}catch(InvalidOperationException){stop=true;}
                Require(stop,"door height");order.vehicle.door_height=height;
            }
            var book=new RailLibrary();
            int taught=0,matched=0;
            for(int i=0;i<order.jobs.Length;i++)
            {
                var portal=new PortalMotion(order,i);
                var review=new DockCycle(portal,book){review=true};
                review.save=s=>taught++;
                int ticks=0;
                while(!portal.docked && ticks++<110000)
                {
                    review.Advance();
                    if(!review.Preview)continue;
                    var f=review.feed;
                    Require(book.Match(f.part)==null,"unnecessary review");
                    var pose=new Pose(f.Pick+Vector3.up*.09f,RailFeed.Facing);
                    for(int k=0;k<72;k++)Require(f.Guide(pose,.096f)==null,"review alignment");
                    int before=book.items.Count;
                    Require(review.Assist("desktop")==null && !review.Preview,"review grasp");
                    Require(book.items.Count==before,"unverified template");
                }
                Require(portal.docked,"review incomplete");
                matched+=review.reuses;
            }
            Require(taught>0 && matched>0 && book.items.Count==taught,"review count");
            var restored=JsonUtility.FromJson<RailLibrary>(JsonUtility.ToJson(book));
            foreach(var j in order.jobs)
                foreach(var item in j.items)
                    if(RailFeed.Accepts(item))Require(restored.Match(item)!=null,"missing after reload");
            Debug.Log($"REVIEW_OK {name} taught={taught} matched={matched}");
            int box=0,rail=0,reuse=0,steps=0;
            float deepest=0;
            for(int i=0;i<order.jobs.Length;i++)
            {
                var portal=new PortalMotion(order,i);
                var cycle=new DockCycle(portal,baseline);
                int ticks=0;
                while(!portal.docked && ticks++<110000)cycle.Advance();
                Require(portal.docked,"incomplete");
                box+=portal.index;rail+=cycle.transfers;reuse+=cycle.reuses;
                deepest=Mathf.Min(deepest,portal.Depth);steps+=portal.report.values.Count;
            }
            Require(box==order.count && rail==taught+matched && reuse>0 && deepest<-8000,"totals");
            Debug.Log($"RAIL_OK {name} boxes={box} pallets={order.jobs.Length} R6={rail} reuse={reuse} dx={deepest} portalTicks={steps}");
        }
    }
}

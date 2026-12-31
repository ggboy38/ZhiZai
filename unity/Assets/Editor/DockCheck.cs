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

    static void Finish(DirectLoad sim)
    {
        int steps=0;
        while(!sim.Finished && !sim.Hold && steps++<400000)
        {
            var last=sim.pose;
            sim.Step();
            Require(Arm.Legal(sim.pose.joints) && Vector3.Distance(last.tip,sim.pose.tip)<.021f,"direct jump");
            if(sim.pose.held)Require((sim.pose.center+Vector3.up*sim.boxes[sim.Count].height*.0005f+
                sim.offset-sim.pose.tip).magnitude<.0002f,"lost seal");
        }
        Require(sim.Finished,"direct stall "+sim.Count+" "+sim.reason);
    }

    static void DirectCheck(PortalOrder order)
    {
        for(int scenario=0;scenario<3;scenario++)
        {
            var sim=new DirectLoad(order,1,scenario);
            if(scenario==2)
            {
                Require(sim.Hold && sim.Count==0 && !sim.pose.held,"low door");
                Debug.Log("DIRECT_BLOCKED no dispatch");continue;
            }
            Finish(sim);
            Require(sim.Count==32 && sim.layers>=2 && sim.columns>=3,"direct count "+sim.Count+" "+sim.layers+" "+sim.columns);
            for(int i=0;i<sim.Count;i++)
            {
                var b=sim.placed[i];b.Expand(-.0004f);
                for(int j=0;j<i;j++)Require(!b.Intersects(sim.placed[j]),"overlap");
                Require(b.min.y<.001f || sim.placed.Exists(t=>Mathf.Abs(t.max.y-b.min.y)<.001f &&
                    t.min.x<=b.min.x && t.min.z<=b.min.z && t.max.x>=b.max.x && t.max.z>=b.max.z),"unsupported");
            }
            Require(!order.jobs[0].done && !order.jobs[0].started,"trial changed order");
            Debug.Log($"DIRECT_OK scenario={scenario} count={sim.Count} layers={sim.layers} columns={sim.columns} detours={sim.detours}");
        }
    }

    static void EventCheck(PortalOrder order)
    {
        var s=new DirectLoad(order,1,0,new DirectBook());
        int old=s.slot;
        Require(s.Zone(old) && s.slot!=old && !s.Select(old),"keep out");
        Require(s.Select(s.slot) && s.FailSeal() && s.spacing>.104f,"regrip");
        for(int i=0;i<300 && !s.pose.held;i++)s.Step();
        var suspended=s.pose.center;
        Require(s.pose.held && s.GateEvent() && s.Hold,"close gate");
        s.Step();
        Require(suspended==s.pose.center && s.GateEvent() && !s.Hold,"safe resume");
        for(int i=0;i<800 && s.pose.tip.z<2;i++)s.Step();
        suspended=s.pose.center;
        old=s.slot;
        Require(s.Occupy() && !s.Hold && s.slot!=old && s.pose.center==suspended,"held reroute");
        for(int i=0;i<3000 && s.Count==0;i++)s.Step();
        Require(s.Count==1,"first placement");
        var frozen=s.placed[0];
        var changed=s.Current.Sample(CartonCase.Normal);
        changed.height=245;
        Require(!s.Revise(s.boxes[0],4,false) && s.Revise(changed,3,false),"measurement");
        changed.code="RUSH-1";
        Require(s.Revise(changed,6,true) && !s.Revise(changed,6,true),"insert");
        Finish(s);
        Require(s.Count==33 && s.placed[0]==frozen,"frozen reroute");
        Debug.Log("DIRECT_REPLAN_OK jam, reseal, reassign under load, remeasure, add, stop, immutable prefix");
    }

    static PortalOrder DirectOrder(PortalOrder original,int count,int limit=30000)
    {
        var items=new PortalOrder.Item[count];
        for(int i=0;i<count;i++)
            items[i]=new PortalOrder.Item{code="D"+i.ToString("D3"),length=490,width=380,
                height=190,grams=6000,limit=limit,vacuum=true};
        return new PortalOrder{vehicle=original.vehicle,jobs=new[]{new PortalOrder.Job{truck=1,stop=3,items=items}}};
    }

    static void DirectTeaching(PortalOrder order)
    {
        var book=new DirectBook();
        var sim=new DirectLoad(DirectOrder(order,1),1,0,book);
        Require(sim.Take() && !sim.Confirm("desktop"),"grip in air");
        void Hand(Vector3 end)
        {
            for(int i=0;i<1600 && (end-sim.pose.tip).magnitude>.0001f;i++)
                Require(sim.Guide(new Pose(end,Quaternion.identity),.096f),"guide "+sim.pose.tip+" to "+end);
            Require((end-sim.pose.tip).magnitude<.0001f,"motion timeout");
        }
        Hand(sim.Pick);
        Require(sim.Confirm("desktop") && sim.sealing && !sim.pose.held,"vacuum dwell");
        for(int k=0;k<10;k++)sim.Step();
        Require(!sim.sealing && sim.pose.held && !sim.Confirm("desktop"),"seal/early drop");
        Hand(sim.Pick+Vector3.up*.16f);
        Hand(new Vector3(sim.target.x,sim.pose.tip.y,DirectLoad.Feed));
        Hand(new Vector3(sim.target.x,sim.pose.tip.y,sim.goal));
        Hand(sim.Drop+Vector3.up*.04f);
        Require(sim.Confirm("desktop") && book.items.Count==0,"unverified skill");
        Finish(sim);
        Require(book.items.Count==1,"skill after return");
        var changed=DirectOrder(order,1);
        var carton=changed.jobs[0].items[0];
        carton.length=550;carton.width=320;carton.height=340;carton.grams=5500;
        var replay=new DirectLoad(changed,1,0,book);
        Finish(replay);
        Require(replay.reuses==1,"cross-size transfer");
        carton.grams=4100;
        Require(!new DirectLoad(changed,1,0,book).reused,"reject weight");
        carton.grams=5500;
        Require(!new DirectLoad(changed,1,2,book).reused,"reject blocked");
        carton.training=CartonCase.WideTape;
        var tape=new DirectLoad(changed,1,0,book);
        Require(tape.reused && tape.review=="抓取复用  路径重算" && tape.spacing>.104f &&
            RailFeed.Seals(carton,tape.offset.z,tape.offset.x,tape.spacing),"recheck wider tape");
        Finish(tape);
        carton.training=CartonCase.Weighted;
        Require(!new DirectLoad(changed,1,0,book).reused,"reject incompatible pick point");
        carton.training=CartonCase.Normal;
        Debug.Log("DIRECT_CUP_ADAPTED_OK wider tape / incompatible pickup rejected");
        Debug.Log("DIRECT_TEACH_OK simulated 490x380x190 to 550x320x340 rejected overweight delta and blocked door");
        var fleet=new DirectLoad(JsonUtility.FromJson<PortalOrder>(Resources.Load<TextAsset>("Dock180").text),1,3);
        Finish(fleet);
        System.IO.Directory.CreateDirectory("dist");
        System.IO.File.WriteAllText("dist/direct-180.json",fleet.Report());
        Require(fleet.Count==180 && fleet.placed[179].center.z<.6f,"full bay");
        var weak=new DirectLoad(DirectOrder(order,3,0),1,0);
        Finish(weak);
        Require(weak.layers==1,"load limit");
        var limited=new DirectLoad(DirectOrder(order,3,6000),1,0);
        Finish(limited);
        Require(limited.layers==2,"cumulative load limit");
        Debug.Log("DIRECT_FULL_OK 4 x 15 x 3 = 180, zero and cumulative support");
    }

    static void LessonCheck(PortalOrder order,bool wideTurn=false)
    {
        var s=DirectLoad.Practice(order);
        Require(s.boxes.Count==3 && s.Current.code=="K07-0029" && !s.Approve(),"no automatic first box");
        s.Step();
        Require(s.AtHome && s.Take() && !s.Confirm("desktop"),"manual start and air grip denial");
        void Move(Vector3 target)
        {
            for(int i=0;i<1300 && (target-s.pose.tip).magnitude>.00012f;i++)
                Require(s.Guide(new Pose(target,Quaternion.identity),.096f),"lesson move "+s.pose.phase);
            Require((target-s.pose.tip).magnitude<.00012f,"lesson guide timeout");
        }
        Move(s.Pick);
        Require(s.Confirm("desktop"),"lesson seal");
        while(s.sealing)s.Step();
        var held=s.pose;
        Move(held.tip);
        Require(!s.Confirm("desktop") && s.pose.held,"block premature drop");
        Require(!s.Guide(new Pose(s.pose.tip+Vector3.right*.1f,Quaternion.identity),.096f)
            && s.pose.tip==held.tip,"reject sliding on table");
        Move(s.Pick+Vector3.up*.16f);
        if(wideTurn)
        {
            // A valid first-box detour. Scaling the sideways excursion to box 3 would exceed the bay.
            Move(new Vector3(.45f,s.pose.tip.y,DirectLoad.Feed));
            Move(new Vector3(.45f,s.pose.tip.y,1.2f));
            Move(new Vector3(s.target.x,s.pose.tip.y,1.2f));
        }
        else Move(new Vector3(s.target.x,s.pose.tip.y,DirectLoad.Feed));
        Move(new Vector3(s.target.x,s.pose.tip.y,s.goal));
        Move(s.Drop+Vector3.up*.04f);
        Require(s.Confirm("desktop") && s.lesson.results.Count==0,"wait for withdrawal");
        for(int i=0;i<4000 && s.Count==0;i++)s.Step();
        Require(s.Count==1 && s.lesson.results[0].points>500 && s.lesson.results[0].source=="desktop" &&
            s.lesson.results[0].rejections>=3,"manual evidence");
        for(int k=1;k<3;k++)
        {
            s.Step();
            Require(s.Count==k && s.AtHome && s.reused && s.Awaiting,"await box "+k+" "+s.review);
            if(wideTurn && k==2)Require(s.review=="抓取复用  路径重算","third box must replan "+s.review);
            Require(s.Approve(),"approve box "+k+" "+s.review);
            for(int i=0;i<5000 && s.Count==k;i++)s.Step();
        }
        Require(s.Finished && s.reuses==2 && s.lesson.results.Count==3 && s.lesson.results[2].grams==5500 &&
            s.lesson.results[2].teacher=="K07-0029" && order.jobs[0].items.Length>3,"same-round transfer");
        var fresh=DirectLoad.Practice(order);
        Require(!fresh.reused && !fresh.Approve() && fresh.lesson.results.Count==0,"no previous lesson");
        Debug.Log(wideTurn?"DIRECT_LESSON_ADAPTED_OK taught detour / cross-size grip reuse / path replanned":
            "DIRECT_LESSON_OK simulated manual / same size / changed size / independent approvals");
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
                    DirectCheck(order);
                    EventCheck(order);
                    DirectTeaching(order);
                    LessonCheck(order);
                    LessonCheck(order,true);
                    var trial=view.OpenBay(1,0);
                    for(int k=0;k<500 && !trial.pose.held;k++)trial.Step();
                    Require(trial.pose.held,"no pickup");
                    trial.ToggleReserve();
                    for(int k=0;k<3000 && trial.Count==0;k++)trial.Step();
                    view.DrawBay(trial,true);
                    Require(trial.reserved.Count==1 && trial.Count==1 && !trial.reserved.Contains(trial.slot),"reserved slot");
                    view.OpenBay(1,2);
                    view.CloseBay();
                    Debug.Log("DIRECT_RESERVED_OK");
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
                    PalletSwap(view,desk.transform,order);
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

    static void PalletSwap(PortalView view,Transform root,PortalOrder order)
    {
        view.heading=24;
        view.scale=1.2f;
        view.Review(3);
        var load=root.Find("Plan review/Body");
        var first=load.Find("T001");
        var second=load.Find("T002");
        Vector3 start=first.localPosition,end=second.localPosition;
        Vector3 hand=first.TransformPoint(new Vector3(.6f,2,.5f));
        Require(view.SuggestSwap() && view.MaxReviewOffset()<view.Before,"recommended swap");
        view.EndSwap(false);
        Require(!view.HasSwap && Mathf.Abs(view.MaxReviewOffset()-349.562f)<.01f,"undo suggestion");
        var ray=new Ray(hand,Vector3.down);
        var pointer=root.Find("Plan review/Pallet pointer").GetComponent<LineRenderer>();
        Require(Mathf.Abs(view.MaxReviewOffset()-349.562f)<.01f,"baseline max offset");
        view.AimPallet(new Ray(hand,Vector3.up));
        Require(pointer.enabled && Vector3.Distance(pointer.GetPosition(1),hand+Vector3.up*3)<.01f &&
            !view.GrabPallet(hand),"visible pointer before target acquisition");
        view.AimPallet(ray);
        Require(pointer.enabled && pointer.GetPosition(1).y>PortalView.Table.y &&
            view.GrabPallet(hand) && !pointer.enabled,"pointer hits and picks from transformed desk");
        view.DragPallet(hand+load.TransformVector(new Vector3(0,0,.4f)));
        Require(view.ReviewOffset(0)<209f && !view.ReleasePallet(),"live offset and invalid release");
        Require(Mathf.Abs(view.ReviewOffset(0)-209.013f)<.01f,"invalid release restores offset");
        view.Review(3);
        view.AimPallet(ray);
        Require(view.GrabPallet(hand),"pick after rollback");
        view.DragPallet(hand+load.TransformVector(end-start));
        Require(Mathf.Abs(view.ReviewOffset(0)-98.216f)<.01f,"candidate offset");
        view.CancelPallet();
        Require(!pointer.enabled && Mathf.Abs(view.MaxReviewOffset()-349.562f)<.01f,"tracking cancellation");
        view.Review(3);
        view.AimPallet(ray);
        Require(view.GrabPallet(hand),"pick after cancel");
        view.DragPallet(hand+load.TransformVector(end-start));
        Require(view.ReleasePallet(),"release on same row destination");
        view.Review(3);
        Require(first.localPosition==end && second.localPosition==start,"positions exchanged");
        Require(Mathf.Abs(view.MaxReviewOffset()-147.447f)<.01f,"adjusted max offset");
        view.Review(4,0,5);
        Require(Mathf.Abs(view.ReviewOffset(5)-84.272f)<.01f,"stop five offset");
        view.Review(3,0,-5,true);
        Require(!view.GrabPallet(hand),"no grabbing separated display");
        view.Review(3,0,0,true);
        Require(Mathf.Abs(order.routes[0].steps[0].center[1]-1010.987f)<.01f &&
            order.jobs[0].dy==-520,"order snapshot unchanged");
        view.EndSwap(true);
        Require(order.jobs[0].dy==520 && Mathf.Abs(view.MaxReviewOffset()-147.447f)<.01f,"commit swap");
        for(int i=0;i<2;i++)
        {
            var test=new PortalMotion(order,i);
            while(!test.docked)test.Tick();
            Require(test.Side==order.jobs[i].dy,"encoder uses new slot");
        }
        order.jobs[0].done=true;
        view.AimPallet(new Ray(first.TransformPoint(new Vector3(.6f,2,.5f)),Vector3.down));
        Require(!view.GrabPallet(hand),"frozen pallet");
        order.jobs[0].done=false;
        Debug.Log("PALLET_SWAP_OK visible pointer on miss / hit and grab / cancellation / 349.562 -> 147.447 mm");
    }
}

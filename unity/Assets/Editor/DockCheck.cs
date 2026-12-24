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
        RailSkill skill=null;
        foreach(string name in new[]{"DockPractice","DockFleet"})
        {
            var order=JsonUtility.FromJson<PortalOrder>(Resources.Load<TextAsset>(name).text);
            var first=order.jobs[0].items[0];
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
                skill=rig.Record("desktop");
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
                var tooHeavy=new PortalOrder.Item{length=490,width=380,height=190,grams=6001};
                Require(!RailFeed.Accepts(tooHeavy) && !skill.Fits(tooHeavy),"load limit");
                int height=order.vehicle.door_height;
                order.vehicle.door_height=150;
                bool stop=false;
                try{new PortalMotion(order,0);}catch(InvalidOperationException){stop=true;}
                Require(stop,"door height");order.vehicle.door_height=height;
            }
            int box=0,rail=0,reuse=0,steps=0;
            float deepest=0;
            for(int i=0;i<order.jobs.Length;i++)
            {
                var portal=new PortalMotion(order,i);
                var cycle=new DockCycle(portal,skill);
                int ticks=0;
                while(!portal.docked && ticks++<110000)cycle.Advance();
                Require(portal.docked,"incomplete");
                box+=portal.index;rail+=cycle.transfers;reuse+=cycle.reuses;
                deepest=Mathf.Min(deepest,portal.Depth);steps+=portal.report.values.Count;
            }
            Require(box==order.count && rail>0 && reuse>0 && deepest<-8000,"totals");
            Debug.Log($"RAIL_OK {name} boxes={box} pallets={order.jobs.Length} R6={rail} reuse={reuse} dx={deepest} portalTicks={steps}");
        }
    }
}

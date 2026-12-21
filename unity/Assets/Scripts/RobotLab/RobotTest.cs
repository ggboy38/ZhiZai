using System;
using UnityEngine;

namespace ZhiZai.Robotics
{
    public static class RobotTest
    {
        public static void Expect(bool ok,string what)
        {
            if (!ok) throw new Exception("ROBOT_CHECK "+what);
        }

        public static Cell Sample(string layout="plain") =>
            new Cell(PlanSnapshot.Parse(Resources.Load<TextAsset>("CellPlan").text),layout);

        public static void Teach(Session s)
        {
            var c=s.cell;
            s.Begin("test");
            s.Pause();
            s.Advance("close",c.tool);
            Expect(s.ticks==0 && s.phase==Phase.Paused,"tracking pause");
            s.Pause(true);
            void Jog(Vector3 goal)
            {
                for(int tick=0;tick<400;tick++)
                {
                    if(Vector3.Distance(c.tool.position,goal)<.0001f) return;
                    s.Advance("move",new Pose(Vector3.MoveTowards(c.tool.position,goal,.006f),Quaternion.identity));
                    Expect(s.clip.result.blocks==0,s.status);
                }
                Expect(false,"jog timeout");
            }
            foreach(var b in c.items)
            {
                var a=b.Contact(false);
                var t=b.Contact(true);
                Jog(new Vector3(a.x,.32f,a.z));
                Jog(a);s.Advance("close",c.tool);
                Jog(new Vector3(a.x,.32f,a.z));
                Jog(new Vector3(t.x,.32f,t.z));
                Jog(t);s.Advance("open",c.tool);
                while(c.settling>0) s.Advance("hold",c.tool);
                if (!c.done) Jog(new Vector3(t.x,.32f,t.z));
            }
            Expect(s.phase==Phase.Success,"recording");
        }

        public static void VerifyClip(Session s,Clip clip)
        {
            s.Play(clip);
            while (s.running) s.Advance("hold",Pose.identity);
            Expect(s.phase==Phase.Success,"replay "+s.status);
        }

        public static void Obstacle(Session s)
        {
            var planner=new Planner();
            var c=s.cell;
            s.Begin("auto");
            while (s.running) planner.Step(s);
            Expect(s.phase==Phase.Assist && c.holding && s.status=="PAYLOAD_BARRIER",
                "guard did not stop at payload: "+s.status);
            var before=c.tool.position;
            var parcel=c.current.pose.position;
            s.Advance("move",Pose.identity);
            Expect(c.tool.position==before && c.current.pose.position==parcel,"assist drift");
            s.Take("test");
            planner.Step(s);
            Expect(s.phase==Phase.Manual && c.tool.position==before,"two owners");
            // Synthetic operator input deliberately uses a higher crossing.
            void Jog(Vector3 goal)
            {
                for(int i=0;i<400 && !c.done;i++)
                {
                    if(Vector3.Distance(goal,c.tool.position)<.0001f) return;
                    s.Advance("move",new Pose(Vector3.MoveTowards(c.tool.position,goal,.005f),Quaternion.identity));
                    Expect(s.clip.result.blocks==1,"detour "+s.status);
                }
                Expect(false,"operator timeout");
            }
            Vector3 over(Vector3 v)=>new Vector3(v.x,.41f,v.z);
            while(!c.done)
            {
                var b=c.current;
                if(!c.holding)
                {
                    Jog(over(b.Contact(false))); Jog(b.Contact(false));
                    s.Advance("close",c.tool);
                    Expect(c.holding,"takeover suction");
                }
                Jog(over(c.tool.position));Jog(over(b.Contact(true))); Jog(b.Contact(true));
                s.Advance("open",c.tool);
                Expect(!c.holding,"takeover release");
                while(c.settling>0) s.Advance("hold",c.tool);
                if (!c.done) Jog(over(b.Contact(true)));
            }
            Expect(s.phase==Phase.Success && s.clip.result.takeovers==1,"assist completion");
        }

        public static void Basics()
        {
            var old=PlanSnapshot.Parse(Resources.Load<TextAsset>("SixBox").text);
            for(int i=0;i<6;i++)
                Expect((Parcel.Local(old.order,old.plan.boxes[i])-
                    new Vector3(0,.4f,.25f+.5f*i)).magnitude<1e-5f,"six box conversion");
            try { _=new Cell(old,"plain"); Expect(false,"full truck accepted"); }
            catch (ArgumentException ex) { Expect(ex.Message.Contains("UNREACHABLE_TARGET"),"range"); }
            var c=Sample();
            var start=c.tool;
            Expect(c.Toggle()=="ALIGN_CUP" && !c.holding,"remote grab");
            Expect(c.Move(new Pose(start.position,new Quaternion()))=="BAD_ROTATION","zero quaternion");
            var large=PlanSnapshot.Parse(Resources.Load<TextAsset>("CellPlan").text);
            large.plan.boxes[0].width=19;
            try { _=new Cell(large,"plain"); Expect(false,"oversized grip"); }
            catch(ArgumentException ex) { Expect(ex.Message.Contains("UNREACHABLE_TARGET"),"size"); }
            Expect(c.Move(new Pose(Vector3.one*3,Quaternion.identity))=="UNREACHABLE_TARGET" &&
                c.tool.position==start.position,"unreachable jump");
            Expect(c.Move(new Pose(new Vector3(.32f,.25f,-.25f),Quaternion.identity))=="JOINT_LIMIT","limit");
            Expect(Arm.Solve(new Pose(new Vector3(0,.23f,0),Quaternion.identity),out _)=="SINGULAR_BASE","singular");
            var grip=new Clutch();
            var hand=new Pose(Vector3.one,Quaternion.Euler(10,40,20));
            grip.Map(Pose.identity,start);
            var mapped=grip.Map(hand,start);
            Expect(mapped.position.x>.4f && Quaternion.Angle(mapped.rotation,start.rotation)>1,"6DoF");
            grip.Release();
            Expect(grip.Map(hand,start).position==start.position,"reacquire");
            for(int i=0;i<15;i++)
            {
                var goal=new Pose(start.position+new Vector3(.004f*i,0,0),Quaternion.Euler(i,-i,i));
                Expect(c.Move(goal)==null && Vector3.Distance(goal.position,c.tool.position)<.0002f &&
                    Quaternion.Angle(goal.rotation,c.tool.rotation)<.1f,"continuous pose");
            }
            c.Reset();
            void Go(Vector3 target)
            {
                for(int i=0;i<400;i++)
                {
                    var next=Vector3.MoveTowards(c.tool.position,target,.006f);
                    var last=c.joints;
                    var error=c.Move(new Pose(next,Quaternion.identity));
                    Expect(error==null,error+" at "+next+" -> "+target);
                    for(int j=0;j<6;j++) Expect(Mathf.Abs(last[j]-c.joints[j])<=Arm.Rate*Arm.Dt+.00001f,"speed");
                    if((c.tool.position-target).magnitude<.0001f) return;
                }
                Expect(false,"timeout");
            }
            foreach(var b in c.items)
            {
                var pick=b.Contact(false);
                var place=b.Contact(true);
                Go(new Vector3(pick.x,.32f,pick.z)); Go(pick);
                var before=b.pose;
                Expect(c.Toggle()==null && c.holding && before.position==b.pose.position,"attach");
                Go(pick+.2f*Vector3.up);
                Expect(c.Toggle()=="ALIGN_SLOT" && c.holding,"release in air");
                Go(place+.2f*Vector3.up); Go(place);
                Expect(c.Toggle()==null && !c.holding && !c.done,"release");
                for(int i=0;i<9;i++) c.Tick();
                if (!c.done) Go(place+.2f*Vector3.up);
            }
            Expect(c.done,"two placements");
            c.Reset();
            var session=new Session(c,"test");
            Teach(session);
            var clip=JsonUtility.FromJson<Clip>(JsonUtility.ToJson(session.clip));
            VerifyClip(session,clip);
            clip.frames[1].tick=0;
            try {session.Play(clip);Expect(false,"bad tick");} catch(FormatException) {}
            clip.frames[1].tick=1;
            clip.frames[2].q[1]+=.02f;
            session.Play(clip);
            while(session.running) session.Advance("hold",Pose.identity);
            Expect(session.phase==Phase.Failed,"tampered joint");
            clip.result.version="other";
            try {session.Play(clip);Expect(false,"bad version");} catch(FormatException) {}
            var guard=new Session(Sample("guard"),"test");
            Obstacle(guard);
            var demo=JsonUtility.FromJson<Clip>(JsonUtility.ToJson(guard.clip));
            VerifyClip(guard,demo);
            try {session.Play(demo);Expect(false,"wrong layout");} catch(FormatException) {}
            foreach(var layout in new[]{"plain","east","west"})
            {
                var auto=new Session(Sample(layout),"test");
                var planner=new Planner();
                auto.Begin("auto");
                while(auto.running) planner.Step(auto);
                Expect(auto.phase==Phase.Success && auto.clip.result.blocks==0,layout+auto.status);
            }
            Debug.Log("ROBOT_BASIC_OK GUARD_REPLAY_OK AUTO_OK");
        }
    }
}

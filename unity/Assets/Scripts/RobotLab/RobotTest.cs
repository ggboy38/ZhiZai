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
            var learned=CrossingSkill.Extract(guard);
            // VerifyClip changed the session to replay; replay must never create skills.
            Expect(learned==null,"replay was treated as teaching");
            var demoSource=new Session(Sample("guard"),"source");
            Expect(demoSource.cell.items[0].kg==2 && demoSource.cell.items[1].kg==1,"lost mass");
            Obstacle(demoSource);
            learned=CrossingSkill.Extract(demoSource);
            Expect(learned!=null && Mathf.Abs(learned.margin-.05f)<.0002f,"relative clearance");
            string dir=System.IO.Path.Combine(Application.temporaryCachePath,"check-"+Guid.NewGuid().ToString("N"));
            try
            {
                learned.Write(dir);
                Expect(CrossingSkill.Find(dir,Sample("guard"))==null,"test data leaked into manual library");
                learned=CrossingSkill.Find(dir,Sample("guard"),true);
                Expect(learned!=null && learned.source==demoSource.clip.result.id,"skill reload");
                Expect(CrossingSkill.Find(dir,Sample(),true)==null,"wrong fixture");
                Debug.Log("SKILL_RELOAD_OK");
            }
            finally
            {
                System.IO.File.Delete(System.IO.Path.Combine(dir,demoSource.clip.result.id+".gap"));
                System.IO.Directory.Delete(dir);
            }
            foreach(bool useSkill in new[]{false,true})
            {
                var other=PlanSnapshot.Parse(Resources.Load<TextAsset>("CellPlan").text);
                other.plan.boxes[0].height=13;
                var actual=new Session(new Cell(other,"guard"),"changed");
                var smart=new Planner(true,useSkill?learned:null);
                actual.Begin("auto");
                while(actual.running) smart.Step(actual);
                Expect(actual.phase==Phase.Success && smart.avoided==2 && actual.clip.result.blocks==0 &&
                    smart.reused==(useSkill?2:0),"adapt "+actual.status);
                VerifyClip(actual,actual.clip);
                Debug.Log($"ADAPTIVE_OK reused={smart.reused} avoided={smart.avoided}");
            }
            CheckBatch();
            Debug.Log("ROBOT_BASIC_OK GUARD_REPLAY_OK AUTO_OK");
        }

        public static void CheckBatch()
        {
            string raw=Resources.Load<TextAsset>("BatchTask").text;
            string key=JsonUtility.FromJson<Batch>(raw).plan_id;
            var task=Batch.Parse(raw,key);
            var snapshot=PlanSnapshot.Parse(Resources.Load<TextAsset>("BatchPlan").text);
            var c=new Cell(snapshot,"stack",task);
            var s=new Session(c,key);
            var planner=new Planner();
            s.Begin("auto");
            while(s.running) planner.Step(s);
            Expect(s.phase==Phase.Success && c.index==6 && s.clip.result.blocks==0,
                $"batch {c.index} {planner.stage} {s.status} at {c.tool.position:F4}");
            foreach(var b in c.items)
                Expect(Vector3.Distance(b.pose.position,b.goal)<.0001f,"stack drift");
            var clip=JsonUtility.FromJson<Clip>(JsonUtility.ToJson(s.clip));
            VerifyClip(s,clip);
            Expect(c.tool.position.y>=c.items[5].travel-.0001f,"missing final retreat");
            Debug.Log($"STACK_REPLAY_OK boxes={s.cell.index} ticks={s.ticks} path={c.distance:F3}");
            // A low payload crossing must be rejected atomically. Drive the
            // same solver and gripper that a manual takeover uses.
            c.Reset();
            void MoveTo(Vector3 target)
            {
                for(int i=0;i<350 && Vector3.Distance(c.tool.position,target)>.0001f;i++)
                {
                    string error=c.Move(new Pose(Vector3.MoveTowards(c.tool.position,target,.005f),Quaternion.identity));
                    Expect(error==null,"negative setup "+error);
                }
                Expect(Vector3.Distance(c.tool.position,target)<.0001f,"setup timeout");
            }
            var pickup=c.current.Contact(false);
            MoveTo(new Vector3(pickup.x,.38f,pickup.z));
            MoveTo(pickup);
            Expect(c.Toggle()==null,"test seal");
            MoveTo(new Vector3(pickup.x,.30f,pickup.z));
            string blocked=null;
            for(int j=0;j<120 && blocked==null;j++)
            {
                var prev=c.tool;
                var box=c.current.pose;
                blocked=c.Move(new Pose(prev.position+Vector3.right*.005f,Quaternion.identity));
                if(blocked!=null) Expect(c.tool.position==prev.position && c.current.pose.position==box.position &&
                    c.holding,"collision committed partial state");
            }
            Expect(blocked=="PAYLOAD_BARRIER","low crossing "+blocked);
            c.Reset();
            int next=Array.FindIndex(c.items,b=>b.layer==2);
            var second=c.items[next];
            // Feed a corrupted manifest, keeping the order itself valid.
            var corrupt=Batch.Parse(raw,key);
            corrupt.targets[next].support="MISSING";
            try { _=new Cell(snapshot,"stack",corrupt);Expect(false,"unsupported layer"); }
            catch(ArgumentException ex){Expect(ex.Message.Contains("STACK SUPPORT"),"support rejected");}
            Debug.Log("STACK_INTERLOCK_OK "+blocked+" "+second.code);
            task.targets[1].source=task.targets[0].source;
            try { _=new Cell(snapshot,"stack",task);Expect(false,"duplicate feed accepted"); }
            catch(ArgumentException ex){ Expect(ex.Message=="STACK SOURCE","source rejected"); }
        }
    }
}

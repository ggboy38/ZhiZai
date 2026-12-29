using System.Collections.Generic;
using UnityEngine;
using Item=ZhiZai.Robotics.PortalOrder.Item;

namespace ZhiZai.Robotics
{
    // Independent dry run on a longitudinal rail, +Z into the bay. One floor lane.
    public sealed class DirectLoad
    {
        public const float RailX=.36f,X=-.21f,Feed=-.78f,Gap=.096f;
        public readonly List<Item> boxes=new List<Item>();
        public readonly List<Bounds> fixtures=new List<Bounds>(),placed=new List<Bounds>();
        public readonly float depth,width,height;
        public readonly int truck,scenario,total;
        public int Count=>placed.Count;
        public bool Finished=>reason!=null;
        public string reason {get;private set;}
        public int skipped {get;private set;}
        public float goal {get;private set;}
        public float clearance {get;private set;}
        public struct Frame
        {
            public Vector3 pivot,tip,center;
            public float[] joints;
            public bool held;
            public string phase;
        }
        public Frame pose {get;private set;}
        readonly List<Frame> route=new List<Frame>();
        readonly Vector3[] links=new Vector3[6];
        int cursor;
        static readonly Quaternion Facing=RailFeed.Facing;

        public DirectLoad(PortalOrder order,int truck,int scenario)
        {
            this.truck=truck;this.scenario=scenario;
            var v=order.vehicle;
            depth=v.length*.001f;width=v.width*.001f;height=v.height*.001f;
            float door=v.door_width>0?Mathf.Min(width,v.door_width*.001f):width;
            float top=v.door_height>0?Mathf.Min(height,v.door_height*.001f):height;
            if(scenario==2)top=Mathf.Min(top,.57f);
            for(int i=-1;i<=1;i+=2)
            {
                fixtures.Add(new Bounds(new Vector3(i*(width/2+.03f),height/2,depth/2),new Vector3(.06f,height,depth)));
                float post=(width-door)/2+.06f;
                fixtures.Add(new Bounds(new Vector3(i*(door+post)/2,height/2,0),new Vector3(post,height,.09f)));
            }
            fixtures.Add(new Bounds(new Vector3(0,height+.04f,depth/2),new Vector3(width,.08f,depth)));
            fixtures.Add(new Bounds(new Vector3(0,height+(top-height)/2+.05f,0),new Vector3(width,height-top+.1f,.09f)));
            fixtures.Add(new Bounds(new Vector3(0,height/2,depth+.03f),new Vector3(width,height,.06f)));
            fixtures.Add(new Bounds(new Vector3(RailX,.09f,(depth-1.1f)/2),new Vector3(.31f,.18f,depth+1.1f)));
            if(scenario==1)
            {
                fixtures.Add(new Bounds(new Vector3(X,.28f,depth-.32f),new Vector3(.53f,.56f,.48f)));
                fixtures.Add(new Bounds(new Vector3(X,.25f,0),new Vector3(.57f,.50f,.07f)));
            }
            foreach(var job in order.jobs)
                if(job.truck==truck && !job.done && !job.started)
                    foreach(var a in job.items)
                    {
                        total++;
                        if(RailFeed.Seals(a,0,0,Gap))boxes.Add(a);
                    }
            goal=depth-.32f;
            if(depth>9.2f+.0001f || width<1.1f || door<1.1f)reason="轨道或门宽不适配";
            else Plan();
        }

        void Plan()
        {
            if(Count==boxes.Count){reason=Count==0?"没有可试装箱":"可用箱已装完";return;}
            var a=boxes[Count];
            Vector3 size=new Vector3(a.FeedLength,a.height,a.FeedWidth)*.001f;
            for(;goal>=.30f;goal-=.60f)
            {
                var slot=new Bounds(new Vector3(X,size.y/2,goal),size);
                if(fixtures.Exists(b=>b.Intersects(slot)) || placed.Exists(b=>b.Intersects(slot))){skipped++;continue;}
                // The door is shared by every slot. A failed crossing cannot be fixed by shortening travel.
                if(!TryRoute(size,.46f) && !TryRoute(size,.535f))
                {
                    route.Clear();reason="进出路径受阻";return;
                }
                cursor=0;pose=route[0];return;
            }
            reason="本列已满";
        }

        // Reservations affect the next dispatch only. Never rewrite a route under load.
        public bool reserveNext;
        public readonly List<float> reserved=new List<float>();
        public bool CanReserve=>!Finished && goal>=.90f && Count+1<boxes.Count;
        public void Step()
        {
            if(Finished)return;
            pose=route[++cursor];
            if(cursor<route.Count-1)return;
            var a=boxes[Count];
            placed.Add(new Bounds(pose.center,new Vector3(a.FeedLength,a.height,a.FeedWidth)*.001f));
            goal-=.60f;
            if(reserveNext)
            {
                reserved.Add(goal);goal-=.60f;skipped++;reserveNext=false;
            }
            Plan();
        }

        // Preflight the round trip before suction. Only execute a fully validated joint sequence.
        bool TryRoute(Vector3 size,float lift)
        {
            route.Clear();
            clearance=lift;
            float y=.84f,z=Feed;
            bool Move(float endY,float endZ,string phase,bool held=false,bool released=false,int wait=1)
            {
                int n=Mathf.Max(wait,Mathf.CeilToInt(Mathf.Max(Mathf.Abs(y-endY)/.005f,Mathf.Abs(z-endZ)/.02f)));
                for(int i=1;i<=n;i++)
                {
                    float t=(float)i/n;
                    Vector3 tip=new Vector3(X,Mathf.Lerp(y,endY,t),Mathf.Lerp(z,endZ,t));
                    var pivot=new Vector3(RailX,.35f,tip.z);
                    var local=new Pose(Quaternion.Inverse(Facing)*(tip+Vector3.up*.026f-pivot),Quaternion.identity);
                    if(Arm.Solve(local,out var q)!=null)return false;
                    if(route.Count>0)for(int k=0;k<6;k++)
                        if(Mathf.Abs(q[k]-route[route.Count-1].joints[k])>Arm.Dt*Arm.Rate)return false;
                    var tcp=Arm.FK(q,links);
                    for(int k=0;k<6;k++)links[k]=pivot+Facing*links[k];
                    var actual=pivot+Facing*(tcp.position-tcp.rotation*Vector3.up*.026f);
                    if(Vector3.Distance(tip,actual)>.00015f)return false;
                    Vector3 center=held?actual-Vector3.up*(size.y/2):
                        new Vector3(X,(released?0:RailFeed.Table)+size.y/2,released?goal:Feed);
                    if(!Clear(pivot,actual,new Bounds(center,size)))return false;
                    route.Add(new Frame{pivot=pivot,tip=actual,center=center,joints=q,held=held,phase=phase});
                }
                y=endY;z=endZ;return true;
            }
            return Move(y,z,"待抓取") && Move(RailFeed.Table+size.y,z,"对位") &&
                Move(y,z,"吸合",wait:9) && Move(lift+size.y,z,"提箱",true) &&
                Move(y,goal,"进车",true) && Move(size.y,z,"下放",true) &&
                Move(y,z,"释放",true,wait:9) && Move(lift+size.y,z,"退让",released:true) &&
                Move(y,Feed,"出车",released:true) && Move(.84f,z,"回位",released:true);
        }

        bool Clear(Vector3 pivot,Vector3 tip,Bounds carton)
        {
            var mount=new Bounds(pivot-Vector3.up*.08f,new Vector3(.33f,.18f,.36f));
            var bar=new Bounds(tip+Vector3.up*.073f,new Vector3(.09f,.053f,.18f));
            bool Hits(Bounds b)=>Cell.Hits(pivot,links[0],.075f,b) || Cell.Hits(links[0],links[1],.052f,b) ||
                Cell.Hits(links[1],links[2],.05f,b) || bar.Intersects(b) || mount.Intersects(b);
            if(carton.min.y<-.00015f || tip.y<carton.max.y-.00015f || Hits(carton))return false;
            bool Blocked(Bounds b)=>carton.Intersects(b) || Hits(b) || Cell.Hits(links[2],tip,.024f,b);
            // The carriage rides on fixture 7, the rail itself.
            for(int i=0;i<fixtures.Count;i++)
                if(i==7?carton.Intersects(fixtures[i]):Blocked(fixtures[i]))return false;
            foreach(var b in placed)if(Blocked(b))return false;
            return true;
        }
    }
}

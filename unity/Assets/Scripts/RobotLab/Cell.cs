using System;
using System.Linq;
using UnityEngine;

namespace ZhiZai.Robotics
{
    [Serializable] public sealed class CellConfig
    {
        public string version;
        public float[] origin,feed,barrier,barrierSize;
        public float pitch,travel;
        public int maxKg;
        public static Vector3 V(float[] a) => new Vector3(a[0],a[1],a[2]);
        public static CellConfig Read() =>
            JsonUtility.FromJson<CellConfig>(Resources.Load<TextAsset>("Cell").text);
    }

    public sealed class Parcel
    {
        public string code;
        public int kg,stop,layer,column;
        public Parcel support;
        public float travel;
        public Vector3 size, start, goal;
        public Pose pose;
        public Vector3 Contact(bool target) => (target ? goal : start) + size.y*.5f*Vector3.up;
        public static Vector3 Local(PlanOrder order, PlanBox box) => new Vector3(
            ((box.lane-.5f)*order.width/order.lanes-order.width*.5f)*.01f,
            box.height*.005f,(box.x+.5f*box.length)*.01f);

        public Bounds Envelope(Pose p)
        {
            Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z));
            return new Bounds(p.position,Abs(p.rotation*Vector3.right)*size.x+
                Abs(p.rotation*Vector3.up)*size.y+Abs(p.rotation*Vector3.forward)*size.z);
        }
    }

    public sealed class Cell
    {
        public readonly CellConfig config;
        public readonly Parcel[] items;
        public readonly bool guarded,stacked;
        public readonly Bounds fence;
        public readonly string layout;
        public readonly float lateral;
        public int index {get; private set;}
        public bool holding {get; private set;}
        public int settling {get; private set;}
        public float[] joints {get; private set;}
        public Pose tool => Arm.FK(joints);
        public bool done => index==items.Length && (!stacked || tool.position.y>=items[index-1].travel-.0001f);
        public bool clearing => index==items.Length && !done;
        public Parcel current => done ? null : items[Math.Min(index,items.Length-1)];
        public float distance {get; private set;}
        Pose relative;
        readonly Vector3[] chain = new Vector3[6];
        static readonly Bounds Pedestal = new Bounds(Vector3.up*.115f,new Vector3(.13f,.23f,.13f));
        static readonly Bounds[] Fixtures = {
            new Bounds(new Vector3(.475f,.61f,.80f),new Vector3(.67f,.34f,.08f)),
            new Bounds(new Vector3(.295f,.22f,.809f),new Vector3(.062f,.44f,.062f)),
            new Bounds(new Vector3(.645f,.22f,.809f),new Vector3(.062f,.44f,.062f)),
            new Bounds(new Vector3(-.66f,.267f,.785f),new Vector3(.068f,.534f,.068f))
        };
        static readonly Parcel Cup=new Parcel {size=new Vector3(.056f,.012f,.056f)};

        public Cell(PlanSnapshot plan, string scene,Batch batch=null)
        {
            _ = new Replay(plan);
            config=CellConfig.Read();
            layout=scene;
            stacked=scene=="stack";
            guarded=scene=="guard" || stacked;
            lateral=scene=="east" ? .035f : scene=="west" ? -.035f : 0;
            if (!guarded && scene!="plain" && scene!="east" && scene!="west")
                throw new ArgumentException("UNKNOWN_LAYOUT");
            fence=new Bounds(CellConfig.V(config.barrier),CellConfig.V(config.barrierSize));
            if(stacked)
            {
                if(batch==null) throw new ArgumentException("STACK TASK REQUIRED");
                config.version=batch.version;
                items=batch.Build(plan.plan.boxes);
                Reset();
                return;
            }
            var boxes=plan.plan.boxes.OrderBy(b=>b.lane).ThenBy(b=>b.x).ToArray();
            if (boxes.Length>2 || boxes.Select(b=>b.lane).Distinct().Count()!=boxes.Length)
                throw new ArgumentException("UNREACHABLE_TARGET: ONE SLOT PER LANE, MAX TWO");
            items=new Parcel[boxes.Length];
            for (int i=0;i<boxes.Length;i++)
            {
                var b=boxes[i];
                var size=.01f*new Vector3(b.width,b.height,b.length);
                var box=new Parcel {code=b.code,kg=b.kg,stop=b.stop,size=size,goal=CellConfig.V(config.origin)+Parcel.Local(plan.order,b),
                    start=CellConfig.V(config.feed)+new Vector3(config.pitch*i,size.y*.5f,lateral)};
                if (b.kg<1 || b.kg>config.maxKg || b.width<10 || b.width>18 || b.length<10 ||
                    b.length>20 || b.height<8 || b.height>14 ||
                    box.goal.x<.179999f || box.goal.x>.500001f ||
                    box.goal.z<.339999f || box.goal.z>.410001f || (i>0 && box.goal.x-items[0].goal.x<.209999f))
                    throw new ArgumentException("UNREACHABLE_TARGET: "+b.code);
                foreach(var target in new[]{false,true})
                    if (Arm.Solve(new Pose(box.Contact(target),Quaternion.identity),out _)!=null)
                        throw new ArgumentException("UNREACHABLE_TARGET: "+b.code);
                items[i]=box;
            }
            Reset();
        }

        public void Reset()
        {
            foreach (var b in items) b.pose=new Pose(b.start,Quaternion.identity);
            if (Arm.Solve(new Pose(new Vector3(0,.395f,.46f),Quaternion.identity),out var q)!=null)
                throw new InvalidOperationException("HOME");
            joints=q; index=settling=0; holding=false; distance=0;
        }

        internal static bool Hits(Vector3 a,Vector3 b,float radius,Bounds obstacle)
        {
            obstacle.Expand(radius*2);
            if (obstacle.Contains(a) || obstacle.Contains(b)) return true;
            return obstacle.IntersectRay(new Ray(a,b-a),out float d) && d<=(a-b).magnitude;
        }

        // Only a flat, correctly aligned box may touch its assigned support.
        // This exception never permits penetration or side contact.
        static bool Supported(Parcel box,Pose pose)
        {
            Vector3 delta=pose.position-box.goal;
            float top=0;
            var baseBox=box.support;
            var load=box.Envelope(pose);
            if(baseBox!=null)
            {
                var under=baseBox.Envelope(baseBox.pose);
                top=under.max.y;
                if(load.min.x<under.min.x-.0001f || load.max.x>under.max.x+.0001f ||
                   load.min.z<under.min.z-.0001f || load.max.z>under.max.z+.0001f) return false;
            }
            return Mathf.Abs(delta.x)<=.0009f && Mathf.Abs(delta.z)<=.0009f &&
                Mathf.Abs(delta.y)<=.0009f && Mathf.Abs(load.min.y-top)<=.00008f &&
                Mathf.Abs(pose.rotation.x)<.00015f && Mathf.Abs(pose.rotation.y)<.00015f &&
                Mathf.Abs(pose.rotation.z)<.00015f;
        }

        // Swept links are sampled in joint space; each shape is conservative
        // at the sample. Never publish a partially checked motion.
        string Check(float[] q,out Pose payload)
        {
            Pose p=Arm.FK(q,chain);
            payload=holding ? new Pose(p.position+p.rotation*relative.position,
                p.rotation*relative.rotation) : Pose.identity;
            var load=holding ? current.Envelope(payload) : default;
            if (holding)
            {
                if (load.min.y<-.0001f) return "PAYLOAD_DECK";
                if (load.Intersects(Pedestal)) return "PAYLOAD_BASE";
                if (guarded && load.Intersects(fence)) return "PAYLOAD_BARRIER";
                foreach(var obstacle in Fixtures)
                    if(load.Intersects(obstacle)) return "PAYLOAD_FIXTURE";
                foreach (var other in items)
                    if (other!=current && load.Intersects(other.Envelope(other.pose)) &&
                        !(other==current.support && Supported(current,payload)))
                        return "PAYLOAD_"+other.code;
            }
            var stemEnd=p.position+p.rotation*Vector3.up*.021f;
            var foot=Cup.Envelope(new Pose(p.position+p.rotation*Vector3.up*.006f,p.rotation));
            foreach(var obstacle in Fixtures)
                if(foot.Intersects(obstacle)) return "TOOL_FIXTURE";
            if (foot.min.y<-.0001f || foot.Intersects(Pedestal)) return "TOOL_BASE";
            if (guarded && foot.Intersects(fence)) return "TOOL_BARRIER";
            if (Hits(chain[1],chain[2],.038f,foot)) return "FOREARM_CUP";
            foreach(var b in items)
                if (!(holding && b==current) && foot.min.y < b.pose.position.y+b.size.y*.5f-.0001f &&
                    foot.Intersects(b.Envelope(b.pose))) return "TOOL_"+b.code;
            for (int i=0;i<3;i++)
            {
                var a=chain[i];
                var end=i==2 ? stemEnd : chain[i+1];
                float radius=i==2 ? .020f : .038f;
                if (Mathf.Min(a.y,end.y)<radius) return "LINK_DECK";
                if (i>0 && Hits(a,end,radius,Pedestal)) return "LINK_BASE";
                if (guarded && Hits(a,end,radius,fence)) return "LINK_BARRIER";
                foreach(var obstacle in Fixtures)
                    if(Hits(a,end,radius,obstacle)) return "LINK_FIXTURE";
                if (holding && Hits(a,end,radius,load)) return "LINK_PAYLOAD";
                foreach(var b in items)
                    if (!(holding && b==current) && Hits(a,end,radius,b.Envelope(b.pose)))
                        return "LINK_"+b.code;
            }
            // Non-adjacent upper arm vs. wrist, stem and cup.
            for (int k=0;k<=12;k++)
            {
                Vector3 point=Vector3.Lerp(chain[2],p.position,k/12f);
                var u=chain[1]-chain[0];
                var nearest=chain[0]+u*Mathf.Clamp01(Vector3.Dot(point-chain[0],u)/u.sqrMagnitude);
                if ((point-nearest).sqrMagnitude<.0064f) return "SELF";
            }
            return null;
        }

        internal bool Probe(Vector3[] path,Vector3 landing)
        {
            if(!holding || current==null)return false;
            var saved=current.pose;
            var q=joints;
            float length=distance;
            try
            {
                for(int i=0;i<=path.Length;i++)
                {
                    var point=i==path.Length ? landing : path[i];
                    int budget=350;
                    while(Vector3.Distance(tool.position,point)>=.0001f)
                    {
                        var next=Vector3.MoveTowards(tool.position,point,.006f);
                        if(--budget<0 || Move(new Pose(next,Quaternion.identity))!=null)return false;
                    }
                }
                return Placed();
            }
            finally{joints=q;distance=length;current.pose=saved;}
        }

        public string Move(Pose goal)
        {
            if (done || settling>0) return "BUSY";
            if(clearing && (Mathf.Abs(goal.position.x-current.goal.x)>.004f ||
                Mathf.Abs(goal.position.z-current.goal.z)>.004f || goal.position.y<tool.position.y-.0001f))
                return "RETRACT_VERTICAL";
            string err=Arm.Solve(goal,out var requested);
            if (err!=null) return err;
            float largest=0;
            for(int i=0;i<6;i++) largest=Mathf.Max(largest,Mathf.Abs(requested[i]-joints[i]));
            if (largest>Mathf.PI) return "BRANCH_CHANGE";
            float scale=Mathf.Min(1,Arm.Rate*Arm.Dt/Mathf.Max(largest,1e-7f));
            int n=Mathf.Max(1,Mathf.CeilToInt(largest*scale/.004f));
            if(stacked)
            {
                // Triangle inequality for all axes, including the payload
                // corner radius. Limit sampled travel to ~2 mm per substep.
                float arc=0;
                for(int j=0;j<6;j++)
                    arc+=Mathf.Abs(requested[j]-joints[j])*(j<2 ? 1.15f : j==2 ? .72f : .32f);
                n=Mathf.Max(n,Mathf.CeilToInt(arc*scale/.002f));
            }
            var q=new float[6];
            Pose load=default;
            for(int s=1;s<=n;s++)
            {
                for(int j=0;j<6;j++) q[j]=Mathf.Lerp(joints[j],requested[j],scale*s/n);
                err=Check(q,out load);
                if (err!=null) return err;
            }
            distance+=Vector3.Distance(tool.position,Arm.FK(q).position);
            joints=q;
            if (holding) current.pose=load;
            return null;
        }

        // Invert the grasp transform instead of assuming a centred pick.
        public Pose Dock
        {
            get
            {
                if(clearing) return new Pose(new Vector3(current.goal.x,current.travel,current.goal.z),
                    Quaternion.identity);
                if(!holding) return new Pose(current.Contact(false),Quaternion.identity);
                var r=Quaternion.Inverse(relative.rotation);
                return new Pose(current.goal-r*relative.position,r);
            }
        }

        public string Toggle()
        {
            if (done || clearing || settling>0) return "BUSY";
            var p=tool;
            if (!holding)
            {
                var delta=p.position-current.Contact(false);
                if (Mathf.Abs(delta.y)>.0015f || delta.magnitude>.009f ||
                    Quaternion.Angle(p.rotation,Quaternion.identity)>2) return "ALIGN_CUP";
                var inv=Quaternion.Inverse(p.rotation);
                relative=new Pose(inv*(current.pose.position-p.position),inv*current.pose.rotation);
                holding=true;
                var error=Check(joints,out _);
                if (error!=null) holding=false;
                return error;
            }
            if (!Placed()) return "ALIGN_SLOT";
            holding=false;
            settling=9;
            return null;
        }

        bool Placed() => stacked ? Supported(current,current.pose) :
            Vector3.Distance(current.pose.position,current.goal)<.012f &&
            Mathf.Abs(current.Envelope(current.pose).min.y)<.0015f &&
            Quaternion.Angle(current.pose.rotation,Quaternion.identity)<2;

        public void Tick()
        {
            if (settling<=0) return;
            if (!Placed()) throw new InvalidOperationException("UNSTABLE");
            if (--settling==0) index++;
        }
    }
}

using System;
using UnityEngine;

namespace ZhiZai.Robotics
{
    [Serializable] public sealed class Job
    {
        public string id, kind, model, version;
        public float x, z, yaw, mass;
        public float[] size;
        public bool barrier;
        public Vector3 Size => new Vector3(size[0],size[1],size[2]);
        public static Job Sample(int i) => JsonUtility.FromJson<Catalog>(
            Resources.Load<TextAsset>("Tasks").text).tasks[i];
        [Serializable] sealed class Catalog { public Job[] tasks; }
    }

    public sealed class Parcel
    {
        public string code;
        public Vector3 size,start,goal;
        public Pose pose;
        public Quaternion angle;

        public Bounds Envelope(Pose p)
        {
            Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z));
            return new Bounds(p.position,Abs(p.rotation*Vector3.right)*size.x+
                Abs(p.rotation*Vector3.up)*size.y+Abs(p.rotation*Vector3.forward)*size.z);
        }
    }

    public sealed class Cell
    {
        public readonly Job job;
        public readonly bool guarded;
        public readonly Parcel[] items;
        public readonly Bounds fence=new Bounds(new Vector3(0,.12f,.4f),new Vector3(.04f,.24f,.2f));
        public Parcel current=>items[0];
        public float[] joints {get;private set;}
        public bool holding {get;private set;}
        public bool done {get;private set;}
        public float distance {get;private set;}
        public Pose tool=>Arm.FK(joints);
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

        public Cell(Job task)
        {
            job=task;
            guarded=task.barrier;
            var b=new Parcel { size=task.Size,code=task.model,
                start=new Vector3(task.x,task.Size.y/2,task.z),
                goal=new Vector3(.325f,task.Size.y/2,.42f),
                angle=Quaternion.Euler(0,task.yaw,0) };
            items=new[]{b};
            b.pose=new Pose(b.start,Quaternion.identity);
            if (task.version!="studio-1" || !(task.mass>0 && task.mass<=3) ||
                Mathf.Min(b.size.x,b.size.z)<.06f || b.size.y<=0 ||
                Arm.Solve(new Pose(b.start+Vector3.up*b.size.y/2,Quaternion.identity),out _)!=null ||
                Arm.Solve(new Pose(b.goal+Vector3.up*b.size.y/2,b.angle),out _)!=null ||
                Arm.Solve(new Pose(new Vector3(0,.395f,.46f),Quaternion.identity),out var q)!=null)
                throw new ArgumentException("INVALID_TASK");
            joints=q;
        }

        // Narrow phase for a rotated load against the vertical barrier.
        bool Blocked(Pose body,Bounds broad)
        {
            if(!guarded || !broad.Intersects(fence))return false;
            Vector3[] a={body.rotation*Vector3.right,body.rotation*Vector3.up,body.rotation*Vector3.forward};
            Vector3[] b={Vector3.right,Vector3.up,Vector3.forward};
            bool Separate(Vector3 axis)
            {
                float radius=0;
                for(int i=0;i<3;i++)
                    radius+=Mathf.Abs(Vector3.Dot(axis,a[i]))*current.size[i]*.5f+
                        Mathf.Abs(Vector3.Dot(axis,b[i]))*fence.extents[i];
                return Mathf.Abs(Vector3.Dot(axis,body.position-fence.center))>radius+.000001f;
            }
            foreach(var x in a)
            {
                if(Separate(x))return false;
                foreach(var y in b)
                    if(Separate(y)||Separate(Vector3.Cross(x,y)))return false;
            }
            return true;
        }

        internal static bool Hits(Vector3 a,Vector3 b,float radius,Bounds obstacle)
        {
            obstacle.Expand(radius*2);
            if (obstacle.Contains(a) || obstacle.Contains(b)) return true;
            return obstacle.IntersectRay(new Ray(a,b-a),out float d) && d<=(a-b).magnitude;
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
                if (Blocked(payload,load)) return "PAYLOAD_BARRIER";
                foreach(var obstacle in Fixtures)
                    if(load.Intersects(obstacle)) return "PAYLOAD_FIXTURE";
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

        public string Move(Pose goal)
        {
            if(done)return "COMPLETE";
            string err=Arm.Solve(goal,out var requested);
            if (err!=null) return err;
            float largest=0;
            for(int i=0;i<6;i++) largest=Mathf.Max(largest,Mathf.Abs(requested[i]-joints[i]));
            if (largest>Mathf.PI) return "BRANCH_CHANGE";
            float scale=Mathf.Min(1,Arm.Rate*Arm.Dt/Mathf.Max(largest,1e-7f));
            int n=Mathf.Max(1,Mathf.CeilToInt(largest*scale/.004f));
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

        public Pose Dock => !holding
            ? new Pose(current.start+Vector3.up*current.size.y/2,Quaternion.identity)
            : new Pose(current.goal-DropRotation*relative.position,DropRotation);
        Quaternion DropRotation => current.angle*Quaternion.Inverse(relative.rotation);

        public string Toggle()
        {
            if(done)return "COMPLETE";
            var p=tool;
            if(!holding)
            {
                var delta=p.position-Dock.position;
                if(Mathf.Abs(delta.x)+.027f>current.size.x/2 ||
                   Mathf.Abs(delta.z)+.027f>current.size.z/2)return "CUP_EDGE";
                if(Mathf.Abs(delta.y)>.0015f || delta.magnitude>.009f ||
                   Quaternion.Angle(p.rotation,Quaternion.identity)>2)return "ALIGN_CUP";
                var inv=Quaternion.Inverse(p.rotation);
                relative=new Pose(inv*(current.pose.position-p.position),inv*current.pose.rotation);
                holding=true;
                var error=Check(joints,out _);
                if(error!=null)holding=false;
                return error;
            }
            if(Vector3.Distance(current.pose.position,current.goal)>.012f ||
                Mathf.Abs(current.Envelope(current.pose).min.y)>.0015f ||
                Quaternion.Angle(current.pose.rotation,current.angle)>2)return "ALIGN_SLOT";
            holding=false;
            done=true;
            return null;
        }
    }
}

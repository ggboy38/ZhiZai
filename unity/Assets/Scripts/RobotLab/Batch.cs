using System;
using UnityEngine;

namespace ZhiZai.Robotics
{
    // Planner output is untrusted, including cached JSON. Reconstruct all
    // physical locations from the signed-off manifest and local fixture.
    [Serializable] public sealed class Batch
    {
        [Serializable] public sealed class Target
        {
            public string code,support;
            public int source,column,layer,kg,stop,travel_mm;
            public float[] feed,goal,size;
        }
        public string plan_id,version,layout,status,task_id;
        public Target[] targets;

        public static Batch Parse(string json,string id)
        {
            var data=JsonUtility.FromJson<Batch>(json);
            if(data==null || data.status!="READY" || data.layout!="stack" ||
               data.version!="stack-1" || data.plan_id!=id || data.task_id!=id+"-stack-stack-1")
                throw new ArgumentException("INVALID STACK TASK");
            return data;
        }

        static bool Same(float[] raw,Vector3 expected) =>
            raw!=null && raw.Length==3 && (CellConfig.V(raw)-expected).sqrMagnitude<1e-10f;

        public Parcel[] Build(PlanBox[] boxes)
        {
            if (targets==null || targets.Length!=boxes.Length || boxes.Length<3 || boxes.Length>6)
                throw new ArgumentException("STACK COUNT");
            var result=new Parcel[boxes.Length];
            var used=new bool[boxes.Length];
            var top=new Parcel[2];
            int[] mass={0,0},height={0,0},bottom={0,0};
            for(int i=0;i<result.Length;i++)
            {
                var t=targets[i];
                if(t==null || t.column<0 || t.column>1 || t.source<0 ||
                   t.source>=used.Length || used[t.source]) throw new ArgumentException("STACK SOURCE");
                used[t.source]=true;
                var b=boxes[t.source];
                int k=t.column, h=b.height*10;
                var below=top[k];
                var size=.01f*new Vector3(b.width,b.height,b.length);
                var start=new Vector3(-.52f+.18f*(t.source%3),size.y*.5f,.295f+.2f*(t.source/3));
                var goal=new Vector3(.22f+.24f*k,height[k]*.001f+size.y*.5f,.4f);
                int travel=Math.Max(240,Math.Max(height[0],height[1]))+h+30;
                if(!Same(t.feed,start) || !Same(t.size,size) || !Same(t.goal,goal) ||
                    t.travel_mm!=travel || t.code!=b.code || t.stop!=b.stop || t.kg!=b.kg ||
                    b.kg<1 || b.kg>3 || b.width<10 || b.width>16 || b.length<10 ||
                    b.length>18 || h<80 || h>110)
                    throw new ArgumentException("STACK GEOMETRY "+b.code);
                if(below==null) bottom[k]=b.kg;
                mass[k]+=b.kg;
                if(t.layer!=(below?.layer??0)+1 || t.layer>3 || mass[k]>6 ||
                   mass[k]-bottom[k]>4 || t.support!=(below?.code??"") ||
                   (below!=null && (below.size.x<size.x || below.size.z<size.z ||
                   below.kg<b.kg || below.stop<b.stop)))
                    throw new ArgumentException("STACK SUPPORT "+b.code);
                height[k]+=h;
                var item=new Parcel {code=b.code,size=size,start=start,goal=goal,
                    kg=b.kg,stop=b.stop,layer=t.layer,column=k,support=below,travel=travel*.001f};
                foreach (var p in new[]{item.Contact(false),item.Contact(true),start,goal})
                {
                    var waypoint=p==start || p==goal ? new Vector3(p.x,item.travel,p.z) : p;
                    if(Arm.Solve(new Pose(waypoint,Quaternion.identity),out _)!=null)
                        throw new ArgumentException("STACK IK "+b.code);
                }
                result[i]=top[k]=item;
            }
            return result;
        }
    }
}

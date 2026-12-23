using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace ZhiZai.Robotics
{
    // Learn just the excess height of a verified upright crossing, not absolute poses.
    [Serializable] public sealed class CrossingSkill
    {
        public float margin;
        public string source,version,mode;
        public Vector3 size;
        public int kg;
        CrossingSkill(Session s,float m,Parcel parcel)
        {
            margin=m;source=s.clip.result.id;version=s.cell.config.version;
            mode=s.clip.result.mode;size=parcel.size;kg=parcel.kg;
        }

        public void Save(string dir)
        {
            if(mode!="vr" && mode!="desktop")throw new InvalidOperationException("MANUAL ONLY");
            Write(dir);
        }
        internal void Write(string dir)
        {
            Directory.CreateDirectory(dir);
            var path=Path.Combine(dir,source+".gap");
            if(File.Exists(path))return;
            File.WriteAllText(path+".tmp",JsonUtility.ToJson(this));
            File.Move(path+".tmp",path);
        }

        public static CrossingSkill Find(string dir,Cell cell,bool testing=false)
        {
            if(cell.layout!="guard" || !Directory.Exists(dir))return null;
            try
            {
                CrossingSkill best=null;
                float score=float.PositiveInfinity;
                foreach(var path in new DirectoryInfo(dir).EnumerateFiles("*.gap")
                    .OrderByDescending(f=>f.LastWriteTimeUtc).Take(128))
                {
                    try
                    {
                        if(path.Length>2048)continue;
                        var item=JsonUtility.FromJson<CrossingSkill>(File.ReadAllText(path.FullName));
                        if(item==null || item.source!=Path.GetFileNameWithoutExtension(path.Name) ||
                            !Guid.TryParseExact(item.source,"N",out _) || item.version!=cell.config.version ||
                            !(item.margin>=.03f && item.margin<=.12f) || item.kg<1 || item.kg>3 ||
                            !(item.mode=="desktop" || item.mode=="vr" || (testing && item.mode=="test")))continue;
                        var a=cell.items[0];
                        float rank=Vector3.Distance(item.size,a.size)+.015f*Math.Abs(item.kg-a.kg);
                        if(item.Compatible(a) && rank<score){score=rank;best=item;}
                    }
                    catch(Exception e) when(e is ArgumentException || e is IOException || e is UnauthorizedAccessException) {}
                }
                return best;
            }
            catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){return null;}
        }

        bool Compatible(Parcel b) => Mathf.Abs(kg-b.kg)<=1 && Vector3.Distance(size,b.size)<=.045f;

        public static CrossingSkill Extract(Session s)
        {
            if(s.phase!=Phase.Success || s.cell.layout!="guard" || s.clip.result.mode=="replay") return null;
            var barrier=s.cell.fence;
            foreach(var f in s.clip.frames)
            {
                if(f.held=="" || f.owner=="auto" || f.fault!="") continue;
                var b=Array.Find(s.cell.items,x=>x.code==f.held);
                if(b==null || Mathf.Abs(f.tcp[0]-barrier.center.x)>.006f ||
                   Mathf.Abs(f.tcp[2]-barrier.center.z)>barrier.extents.z ||
                   Mathf.Abs(f.tcp[6])<.99999f) continue;
                float extra=f.tcp[1]-b.size.y-barrier.max.y;
                if(extra>=.0299f && extra<=.12f) return new CrossingSkill(s,Mathf.Max(.03f,extra),b);
            }
            return null;
        }

        public bool Applies(Cell c) => c.config.version==version && c.layout=="guard" && c.holding && Compatible(c.current) &&
            c.current.kg<=3 && c.current.size.y>=.0799f && c.current.size.y<=.1401f;
    }

    public sealed partial class Planner
    {
        readonly bool adaptive;
        readonly CrossingSkill skill;
        Queue<Vector3> waypoints;
        public int avoided {get;private set;}
        public int reused {get;private set;}
        public string route {get;private set;}="";
        public Planner(bool smart=false,CrossingSkill hint=null){adaptive=smart;skill=hint;}

        // Dry-run each bounded candidate through the same rate-limited IK and swept
        // collision checks as execution. Reject even a valid transit if descent fails.
        bool Route(Session s,Vector3 goal,Vector3 target)
        {
            var c=s.cell;
            var a=c.tool.position;
            float floor=c.fence.max.y+c.current.size.y;
            Vector3 at(Vector3 p,float y) => new Vector3(p.x,y,p.z);
            bool Try(string label,params Vector3[] path)
            {
                if(!c.Probe(path,target)) return false;
                route=label;
                waypoints=new Queue<Vector3>(path);
                if(label!="DIRECT") avoided++;
                if(label=="SKILL") reused++;
                return true;
            }
            if(Try("DIRECT",goal)) return true;
            if(skill!=null && skill.Applies(c))
            {
                float y=Mathf.Max(a.y,floor+skill.margin);
                if(Try("SKILL",at(a,y),at(goal,y))) return true;
            }
            foreach(float y in new[]{Mathf.Max(a.y,floor+.03f),Mathf.Max(a.y,floor+.07f)})
                if(Try("RAISE",at(a,y),at(goal,y))) return true;
            float offset=c.fence.extents.z+c.current.size.z*.5f+.035f;
            foreach(float dz in new[]{offset,-offset})
            {
                float z=c.fence.center.z+dz;
                if(Try("SIDE",new Vector3(a.x,a.y,z),new Vector3(goal.x,goal.y,z),goal)) return true;
            }
            s.NeedHelp();
            return false;
        }

        void Transfer(Session s,Vector3 goal,Vector3 target)
        {
            if(waypoints==null && !Route(s,goal,target)) return;
            var c=s.cell;
            var next=waypoints.Peek();
            s.Advance("move",new Pose(Vector3.MoveTowards(c.tool.position,next,.006f),Quaternion.identity));
            if(s.phase!=Phase.Auto || Vector3.Distance(c.tool.position,next)>=.0001f)return;
            waypoints.Dequeue();
            if(waypoints.Count==0){waypoints=null;stage=Stage.Lower;}
        }
    }
}

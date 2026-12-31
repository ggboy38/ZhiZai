using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ZhiZai.Robotics
{
    [Serializable] public sealed class DirectSkill
    {
        public int length,width,height,grams;
        public string source,code;
        public float u,v,gap,bottom;
        public Vector3 destination;
        public Vector3[] path;
    }

    [Serializable] public sealed class DirectBook
    {
        public List<DirectSkill> items=new List<DirectSkill>();
        [NonSerialized] public bool dirty;
        static string FileName=>Path.Combine(Application.persistentDataPath,"direct-mobile-1.json");
        public static DirectBook Read()
        {
            if(!File.Exists(FileName))return new DirectBook();
            var b=JsonUtility.FromJson<DirectBook>(File.ReadAllText(FileName));
            if(b==null || b.items==null || b.items.Count>16)throw new InvalidDataException("DIRECT LIBRARY");
            return b;
        }
        public void Learn(DirectSkill s)
        {
            items.Insert(0,s);
            if(items.Count>16)items.RemoveAt(16);
            dirty=true;
        }
        public void Save()
        {
            var temp=FileName+".tmp";
            File.WriteAllText(temp,JsonUtility.ToJson(this));
            if(File.Exists(FileName))File.Replace(temp,FileName,null);else File.Move(temp,FileName);
            dirty=false;
        }
    }

    public sealed partial class DirectLoad
    {
        readonly DirectBook book;
        DirectSkill candidate;
        public bool sealing {get;private set;}
        int guided;
        public bool manual {get;private set;}
        public bool reused {get;private set;}
        public bool Take()
        {
            if(!targetValid || Finished || manual || gateClosed || book==null || pose.phase=="退出" ||
                pose.phase=="释放" || !Fits(slot,out _))return false;
            if(route.Count>cursor)route.RemoveRange(cursor+1,route.Count-cursor-1);
            if(route.Count==0)route.Add(pose);
            guided=0;manual=true;denied=null;mapped=null;reason=null;reused=false;candidate=null;
            return true;
        }
        public bool Guide(Pose desired,float gap)
        {
            if(!manual || sealing || route.Count>=6000 || float.IsNaN(gap) || float.IsInfinity(gap))return false;
            if(!pose.held)spacing=Mathf.Clamp(gap,.064f,.116f);
            var end=Vector3.MoveTowards(pose.tip,desired.position,.018f);
            end.y=Mathf.MoveTowards(pose.tip.y,end.y,.005f);
            if(pose.held && pose.center.y-Current.height*.0005f<RailFeed.Table+.012f &&
                Mathf.Abs(pose.center.x-X)<.29f && Mathf.Abs(pose.center.z-Feed)<.30f &&
                (Mathf.Abs(end.x-pose.tip.x)>.0001f || Mathf.Abs(end.z-pose.tip.z)>.0001f))
            {
                if(end.y<=pose.tip.y)return Deny("先向上提箱");
                end=new Vector3(pose.tip.x,end.y,pose.tip.z);
            }
            var rotation=pose.held?Quaternion.identity:Quaternion.RotateTowards(pose.rotation,desired.rotation,1.2f);
            if(Quaternion.Angle(rotation,Quaternion.identity)>12 ||
               !Solve(end,rotation,pose.held,false,"人工接管",pose,out var f))return Deny("碰撞或关节限位");
            if((f.tip-pose.tip).sqrMagnitude<1e-10f && Quaternion.Angle(rotation,pose.rotation)<.01f)return true;
            route.Add(f);pose=f;cursor++;if(f.held)guided++;
            return true;
        }

        public bool Confirm(string source)
        {
            if(!manual || sealing || (source!="vr" && source!="desktop"))return false;
            if(!pose.held)
            {
                var d=pose.tip-Pick;
                if(d.y<-.0001f || d.y>.012f || Quaternion.Angle(pose.rotation,Quaternion.identity)>1 ||
                   !RailFeed.Seals(Current,d.z,d.x,spacing))return Deny("检查箱面距离和双盘间距");
                offset=new Vector3(d.x,0,d.z);
                if(!Move(Pick+offset,"吸合",wait:9) || !Move(Pick+offset,"持箱",true))
                {route.RemoveRange(cursor+1,route.Count-cursor-1);return false;}
                sealing=true;
                return true;
            }
            Vector3 delta=pose.tip-Drop;
            if(Mathf.Abs(delta.x)>.035f || Mathf.Abs(delta.z)>.035f || delta.y<-.0001f || delta.y>.075f)return Deny("未到落点  保持吸合");
            if(!Return())
            {
                route.RemoveRange(cursor+1,route.Count-cursor-1);
                return Deny("退出路径受阻");
            }
            if(guided<3){manual=false;return true;}
            var points=new List<Vector3>();
            for(int i=0;i<=cursor;i++)
            {
                var f=route[i];
                if(!f.held)continue;
                var p=f.tip-offset;
                points.Add(new Vector3((p.x-X)/(target.x-X),p.y-Current.height*.001f,(p.z-Feed)/(goal-Feed)));
            }
            candidate=new DirectSkill{source=source,code=Current.code,length=Current.FeedLength,
                width=Current.FeedWidth,height=Current.height,grams=Current.grams,path=points.ToArray(),
                destination=target,bottom=target.y,gap=spacing,u=offset.x/(Current.FeedWidth*.001f),v=offset.z/(Current.FeedLength*.001f)};
            approved=true;manual=false;
            return true;
        }

        bool Compatible(DirectSkill s,out float lift)
        {
            lift=0;
            if(s==null || (s.source!="vr" && s.source!="desktop") || s.path==null ||
                s.path.Length<2 || s.path.Length>6000 || s.grams<=0 || s.grams>6000 ||
                System.Math.Abs((long)s.grams-Current.grams)>750 || s.length<160 || s.width<160 || s.height<80 ||
                Mathf.Abs(s.length-Current.FeedLength)>100 || Mathf.Abs(s.width-Current.FeedWidth)>100 ||
                Mathf.Abs(s.height-Current.height)>160 || !(s.gap>=.064f && s.gap<=.116f) ||
                !(s.bottom>=0 && s.bottom<=1.36f))return false;
            foreach(var p in s.path)
            {
                if(!(Mathf.Abs(p.x)<=6 && Mathf.Abs(p.z)<=6 && p.y>=-.0002f && p.y<=1.5f))return false;
                lift=Mathf.Max(lift,p.y);
            }
            return true;
        }

        bool Replay(DirectSkill s,Vector3 grip)
        {
            if(!Begin(s.gap,grip))return false;
            foreach(var p in s.path)
            {
                var tip=new Vector3(X+p.x*(target.x-X),p.y+Current.height*.001f+(target.y-s.bottom)*Mathf.Clamp01(p.z),Feed+p.z*(goal-Feed))+offset;
                if(Vector3.Distance(tip,route[route.Count-1].tip)>.26f || !Move(tip,"复用示教",true))return false;
            }
            return Vector3.Distance(route[route.Count-1].tip,Drop)<=.1f && Return();
        }

        bool Adapt(DirectSkill s,Vector3 grip,float lift)
        {
            // Keep the relative pick point. Only change cup spacing within the current seal envelope.
            float bias=Mathf.Abs(grip.x);
            float tape=Current.training==CartonCase.WideTape?.052f:.038f;
            float min=Mathf.Max(.064f,2*(tape+bias)+.0001f);
            float max=Mathf.Min(.116f,Current.FeedWidth*.001f-2*(.025f+bias)-.0001f);
            float gap=s.gap;
            if(!RailFeed.Seals(Current,grip.z,grip.x,gap) && min<=max)gap=Mathf.Clamp(s.gap,min,max);
            review="吸盘接触不合格";
            if(!RailFeed.Seals(Current,grip.z,grip.x,gap))return false;

            // The new route clears the current support and respects the door headroom.
            // Through still checks every carried step, release and withdrawal.
            review="避障受阻  请接管";
            float minimum=TravelHeight;
            float preferred=Mathf.Min(Mathf.Max(lift,minimum),doorTop-Current.height*.001f-.115f);
            if(preferred>minimum+.005f && PlanTransit(gap,grip,preferred))return true;
            return PlanTransit(gap,grip,minimum);
        }

        bool TryReuse(DirectSkill s)
        {
            review="箱规或重量超限";
            if(!Compatible(s,out float lift))return false;
            var grip=new Vector3(s.u*Current.FeedWidth,0,s.v*Current.FeedLength)*.001f;
            if(Replay(s,grip))
            {
                detour=false;clearance=lift;
                review=s.length==Current.FeedLength && s.width==Current.FeedWidth &&
                    s.height==Current.height && s.grams==Current.grams?"同规格复验通过":"跨规格复验通过";
            }
            else if(Adapt(s,grip,lift))review="抓取复用  路径重算";
            else return false;
            mapped=s;reused=true;
            return true;
        }
    }
}

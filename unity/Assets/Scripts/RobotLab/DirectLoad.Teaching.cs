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

        bool Replay(DirectSkill s)
        {
            review="箱规或重量超限";
            if(s==null || (s.source!="vr" && s.source!="desktop") || s.path==null ||
                s.path.Length<2 || s.path.Length>6000 || s.grams<=0 || s.grams>6000 ||
                Math.Abs((long)s.grams-Current.grams)>750 || s.length<160 || s.width<160 || s.height<80 ||
                Mathf.Abs(s.length-Current.FeedLength)>100 || Mathf.Abs(s.width-Current.FeedWidth)>100 ||
                Mathf.Abs(s.height-Current.height)>160)return false;
            review="吸盘接触不合格";
            if(!Begin(s.gap,new Vector3(s.u*Current.FeedWidth,0,s.v*Current.FeedLength)*.001f))return false;
            review="持箱路径受阻";
            float high=0;
            foreach(var p in s.path)
            {
                if(!(Mathf.Abs(p.x)<=6 && Mathf.Abs(p.z)<=6 && p.y>=-.0002f && p.y<=1.5f))return false;
                var tip=new Vector3(X+p.x*(target.x-X),p.y+Current.height*.001f+(target.y-s.bottom)*Mathf.Clamp01(p.z),Feed+p.z*(goal-Feed))+offset;
                if(Vector3.Distance(tip,route[route.Count-1].tip)>.26f || !Move(tip,"复用示教",true))return false;
                high=Mathf.Max(high,p.y);
            }
            review="下放或退出受阻";
            if(Vector3.Distance(route[route.Count-1].tip,Drop)>.1f || !Return())return false;
            clearance=high;detour=false;return true;
        }
    }
}

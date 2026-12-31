using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ZhiZai.Robotics
{
    [Serializable] public sealed class DirectLesson
    {
        [Serializable] public sealed class Result
        {
            public string box,source,teacher,decision,lastRejection;
            public int points,grams,length,width,height,rejections,hints,slot;
            public float seconds;
        }
        public string plan,pallet,session=Guid.NewGuid().ToString("N");
        public List<Result> results=new List<Result>();
        [NonSerialized] public Result current=new Result();
        [NonSerialized] public float start=Time.realtimeSinceStartup;
        public void Save()
        {
            string file=Path.Combine(Application.persistentDataPath,"lesson-"+session+".json");
            string temp=file+".tmp";
            File.WriteAllText(temp,JsonUtility.ToJson(this,true));
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        }
    }

    public sealed partial class DirectLoad
    {
        public DirectLesson lesson {get;private set;}
        public string review {get;private set;}
        public string denied {get;private set;}
        DirectSkill mapped;
        bool approved;
        public bool Awaiting=>lesson!=null && !Finished && !manual && !approved;
        public static DirectLoad Practice(PortalOrder order)
        {
            var job=order.jobs[0];
            if(job.items.Length<3 || job.done || job.started)throw new InvalidDataException("Expected untouched practice manifest");
            var copy=new PortalOrder.Job{truck=job.truck,stop=job.stop,pallet=job.pallet,items=new[]{job.items[0],job.items[1],job.items[2]}};
            var sim=new DirectLoad(new PortalOrder{jobs=new[]{copy},vehicle=order.vehicle},job.truck,4,new DirectBook());
            if(sim.boxes.Count!=3)throw new InvalidDataException("Missing training cartons");
            sim.lesson=new DirectLesson{plan=order.id,pallet=job.pallet};
            return sim;
        }

        public bool Approve()
        {
            if(!Awaiting || !AtHome || !reused || Hold || mapped==null)return false;
            approved=true;
            return true;
        }
        bool Deny(string why)
        {
            denied=why;
            if(lesson!=null){lesson.current.rejections++;lesson.current.lastRejection=why;}
            return false;
        }

        void LogReuse()
        {
            if(lesson!=null && Count>0)
                Debug.Log($"VR_REUSE box={Current.code} result={review??reason} mode={(reused?"reuse":"manual")}");
        }

        void RecordLesson()
        {
            var skill=candidate??mapped;
            if(skill==null)throw new InvalidOperationException("Missing manual or approved route");
            var r=lesson.current;
            r.box=Current.code;r.slot=slot;r.teacher=skill.code;r.source=skill.source;
            r.length=Current.FeedLength;r.width=Current.FeedWidth;r.height=Current.height;r.grams=Current.grams;
            r.decision=candidate!=null?"人工示教":review;
            r.points=skill.path.Length;r.seconds=Time.realtimeSinceStartup-lesson.start;
            lesson.results.Add(r);
            lesson.current=new DirectLesson.Result();
            lesson.start=Time.realtimeSinceStartup;
        }

        public bool Ready
        {
            get
            {
                if(!manual || sealing)return false;
                var d=pose.tip-(pose.held?Drop:Pick);
                if(pose.held)return Mathf.Abs(d.x)<=.035f && Mathf.Abs(d.z)<=.035f && d.y>=-.0001f && d.y<=.075f;
                return d.y>=-.0001f && d.y<=.012f && Quaternion.Angle(pose.rotation,Quaternion.identity)<=1 &&
                    RailFeed.Seals(Current,d.z,d.x,spacing);
            }
        }

        // The same relative controller mapping drives XR and the editor's simulated hand.
        public bool Hand(Clutch clutch,Pose hand,bool grip,bool level,bool fine,float axis,float dt)
        {
            if(!manual || sealing)return false;
            if(!grip)clutch.Release();
            var tool=new Pose(pose.tip,pose.rotation);
            var desired=grip?clutch.Map(hand,tool,fine?.32f:pose.held?3f:.65f):tool;
            if(level && !pose.held)desired.rotation=Quaternion.identity;
            if(Mathf.Abs(axis)<=.35f)axis=0;
            if(!grip && !level && axis==0)return true;
            if(!pose.held && desired.position.y<Pick.y && pose.tip.y>=Pick.y-.0001f &&
                Mathf.Abs(desired.position.x-X)<.05f && Mathf.Abs(desired.position.z-Feed)<.05f)
                desired.position.y=Pick.y;
            return Guide(desired,spacing+axis*Mathf.Min(dt,.05f)*.05f);
        }

        public Vector3[] Trace(bool original)
        {
            var list=new List<Vector3>();
            if(original && mapped!=null)
            {
                foreach(var p in mapped.path)
                    list.Add(new Vector3(X+p.x*(mapped.destination.x-X)+mapped.u*mapped.width*.001f,
                        p.y+mapped.height*.001f,Feed+p.z*(mapped.destination.z-Feed)+mapped.v*mapped.length*.001f));
            }
            else if(!original)
                foreach(var p in route)if(p.held)list.Add(p.tip);
            return list.ToArray();
        }
    }
}

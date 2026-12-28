using System;
using UnityEngine;

namespace ZhiZai.Robotics
{
    // Interlocked pre-feed. The portal encoder clock advances only after a complete handoff.
    public sealed class DockCycle
    {
        public readonly PortalMotion portal;
        public RailFeed feed {get;private set;}
        readonly RailLibrary library;
        public bool review;
        public int transfers,reuses;
        public bool waiting;
        public Action<RailSkill> save;
        RailSkill pending;
        int supplied=-1;
        public DockCycle(PortalMotion p,RailLibrary book=null)
        {
            portal=p;portal.railZone=true;library=book??new RailLibrary();
        }
        public bool Home => !portal.held && portal.X==2450 && portal.Y==500 && portal.Z==2140 && portal.Angle==0;
        public bool Active => feed!=null && !feed.ready;
        public bool Preview => Active && feed.stage==RailFeed.Stage.Ready;

        // Called once per simulation tick until accepted or rejected. Never change the box pose.
        public string Assist(string source)
        {
            if(!Preview || !feed.AssistedTarget(out var goal,out float gap))return "B TO RECENTER";
            string error=feed.Guide(goal,Mathf.MoveTowards(feed.spacing,gap,.001f));
            if(error!=null)return error;
            if(Vector3.Distance(goal.position,feed.tcp.position)>.00001f ||
                Quaternion.Angle(goal.rotation,feed.tcp.rotation)>.05f ||
                Mathf.Abs(feed.spacing-gap)>.00001f)return null;
            return Confirm(source);
        }

        public string Confirm(string source)
        {
            if(!Preview)return "WAIT FOR R6";
            var candidate=feed.Record(source);
            if(candidate==null || !RailFeed.Probe(feed.part,candidate))return "CHECK GAP / LIFT / TILT";
            pending=candidate;
            feed.Begin(candidate);waiting=false;
            return null;
        }

        public void Advance()
        {
            if(portal.index<portal.job.items.Length && supplied!=portal.index && Home && !Active)
            {
                var a=portal.job.items[portal.index];
                if(RailFeed.Accepts(a))
                {
                    feed=new RailFeed(a);
                    if(waiting)return;
                    var skill=library.Match(a);
                    if(skill!=null){feed.Begin(skill);reuses++;}
                    else if(review)return;
                    else feed.Begin();
                }
                else supplied=portal.index;
            }
            if(Active)
            {
                if(!Home)throw new InvalidOperationException("HANDOFF INTERLOCK");
                if(Preview)return;
                var error=feed.Step();
                if(error!=null)throw new InvalidOperationException(feed.part.code+" "+error);
                if(feed.ready)
                {
                    transfers++;supplied=portal.index;
                    if(pending!=null)
                    {
                        var skill=pending;pending=null;
                        library.Learn(skill);save?.Invoke(skill);
                    }
                }
            }
            else
            {
                if(portal.NextGrip && supplied!=portal.index)
                    throw new InvalidOperationException("NO HANDOFF");
                portal.Tick();
            }
        }
    }
}

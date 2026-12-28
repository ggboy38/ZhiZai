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
        public CartonCase nextCase;
        public int transfers,reuses,lane,detours;
        public bool blocked {get;private set;}
        public bool CanInspect => Home && !Active && portal.index<portal.job.items.Length &&
            supplied!=portal.index && RailFeed.Accepts(portal.job.items[portal.index]);
        public void SetLane(int value)
        {
            if(Active)throw new InvalidOperationException("FINISH ACTIVE FEED");
            LabRoute.Gate(value);
            lane=value;blocked=false;
        }
        public bool waiting,gateQueued,manual;
        public bool Carrying => trail!=null && Active && feed.stage==RailFeed.Stage.Lift && feed.held;
        System.Collections.Generic.List<Vector3> trail;
        public string Drag(Vector3 goal)
        {
            if(!Carrying)return "NOT CARRYING";
            var before=feed.CarryPoint;
            string error=feed.Follow(feed.BoundCarry(goal));
            if(error==null && before!=feed.CarryPoint && trail.Count<=2048)trail.Add(feed.CarryPoint);
            return error;
        }
        public string Drop()
        {
            if(!Carrying || !feed.AtLanding)return "LANDING ZONE";
            pending.carry=trail.ToArray();
            if(!RailFeed.Probe(feed.part,pending,feed.obstruction,feed.sidePost))
            {
                // An overlong or unreplayable demonstration still has to land and retreat safely.
                if(feed.ValidateLanding()!=null)return "RETURN BLOCKED";
                Debug.LogWarning("DOCK_NO_SAVE invalid carry");
                pending=null;
            }
            trail=null;
            feed.Land();
            return null;
        }
        public bool RouteHold {get;private set;}
        public bool GateRaised => Active && feed.obstruction.HasValue;
        public string ResumeRoute(float height,float shift,string source)
        {
            if(!RouteHold)return "NOT HOLDING";
            string reason=feed.ValidateRoute(height,shift);
            if(reason!=null)return reason;
            pending=feed.AuthorRoute(height,shift,source);
            if(pending==null)return "INVALID TEMPLATE";
            RouteHold=false;
            return null;
        }

        public Action<RailSkill> save;
        RailSkill pending;
        public RailSkill approved;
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
            if(manual)trail=new System.Collections.Generic.List<Vector3>();
            feed.Begin(candidate);waiting=false;
            return null;
        }

        public void Advance()
        {
            if(blocked)return;
            if(portal.index<portal.job.items.Length && supplied!=portal.index && Home && !Active)
            {
                var a=portal.job.items[portal.index];
                if(RailFeed.Accepts(a))
                {
                    if(nextCase!=CartonCase.Normal)
                    {
                        a=a.Sample(nextCase);nextCase=CartonCase.Normal;
                        waiting=true;
                    }
                    if(lane==3){blocked=true;return;}
                    feed=new RailFeed(a){obstruction=LabRoute.Gate(lane),sidePost=lane==2};
                    if(waiting)return;
                    bool authorized=approved!=null && approved.Fits(a) && LabRoute.Probe(a,approved,lane);
                    var skill=authorized?approved:LabRoute.Find(a,library,lane);
                    approved=null;
                    if(gateQueued && skill!=null && skill.carry!=null && skill.carry.Length>0)
                    {
                        if(!RailFeed.Probe(a,skill,RailFeed.RaisedGate))skill=null;
                        else {feed.obstruction=RailFeed.RaisedGate;gateQueued=false;}
                    }
                    if(skill==null && gateQueued)skill=LabRoute.Find(a,new RailLibrary(),lane);
                    if(skill==null || (review && skill.generated && !authorized))return;
                    feed.Begin(skill);
                    if(!skill.generated)reuses++;
                    if(skill.crossHeight>skill.lift || (lane!=0 && skill.carry!=null && skill.carry.Length>0))detours++;
                }
                else supplied=portal.index;
            }
            if(Active)
            {
                if(!Home)throw new InvalidOperationException("HANDOFF INTERLOCK");
                if(Preview || RouteHold || Carrying)return;
                if(gateQueued && feed.StartOfTransfer &&
                    !feed.obstruction.HasValue)
                {
                    gateQueued=false;
                    feed.obstruction=RailFeed.RaisedGate;
                    if(feed.ValidateRoute(feed.crossHeight,feed.side)!=null)
                    {
                        RouteHold=true;
                        Debug.Log("DOCK_BLOCKED "+feed.part.code);
                        return;
                    }
                }
                var error=feed.Step();
                if(error!=null)throw new InvalidOperationException(feed.part.code+" "+error);
                if(Carrying && gateQueued){gateQueued=false;feed.obstruction=RailFeed.RaisedGate;}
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

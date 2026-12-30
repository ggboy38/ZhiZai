using System.Collections.Generic;
using UnityEngine;

namespace ZhiZai.Robotics
{
    public sealed partial class DirectLoad
    {
        public struct Frame
        {
            public Vector3 pivot,tip,center;
            public Quaternion rotation;
            public float[] joints;
            public bool held;
            public string phase;
        }
        public Frame pose {get;private set;}
        public Vector3 offset {get;private set;}
        public float spacing {get;private set;}=Gap;
        public float clearance {get;private set;}
        public bool gateClosed {get;private set;}
        public bool detour {get;private set;}
        readonly List<Frame> route=new List<Frame>();
        readonly Vector3[] links=new Vector3[6];
        int cursor;
        public Vector3 Pick=>new Vector3(X,RailFeed.Table+Current.height*.001f,Feed);
        public Vector3 Drop=>target+Vector3.up*(Current.height*.001f)+offset;
        public Bounds Gate=>new Bounds(new Vector3(0,height/2,0),new Vector3(width,height,.08f));
        public static readonly Bounds Table=new Bounds(new Vector3(X,.20f,Feed),new Vector3(.59f,.4f,.64f));
        static readonly Vector3 Park=new Vector3(X,.84f,Feed);
        Frame Home()
        {
            var p=new Vector3(X,.35f,Feed-.57f);
            var err=Arm.Solve(new Pose(Park+Vector3.up*.026f-p,Quaternion.identity),out var q);
            if(err!=null)throw new System.InvalidOperationException(err);
            return new Frame{pivot=p,tip=Park,rotation=Quaternion.identity,joints=q,
                center=Pick-Vector3.up*Current.height*.0005f,phase="待抓取"};
        }

        bool Clear(Frame f)
        {
            Vector3 pivot=f.pivot,tip=f.tip;
            var carton=new Bounds(f.center,Size(Current));
            carton.Expand(-.0003f);
            var mast=new Bounds(pivot-Vector3.up*pivot.y*.5f,new Vector3(.37f,pivot.y,.40f));
            var bar=new Bounds(tip+f.rotation*Vector3.up*.073f,new Vector3(.19f,.064f,.13f));
            bool Hits(Bounds b)=>Cell.Hits(pivot,links[0],.075f,b) || Cell.Hits(links[0],links[1],.052f,b) ||
                Cell.Hits(links[1],links[2],.05f,b) || bar.Intersects(b) || mast.Intersects(b);
            bool Block(Bounds b)=>carton.Intersects(b) || Hits(b) || Cell.Hits(links[2],tip,.026f,b);
            if(carton.min.y<0 || Hits(carton) || Cell.Hits(links[1],links[2],.05f,mast))return false;
            for(int i=-1;i<=1;i+=2)
            {
                var lip=tip+f.rotation*Vector3.right*(i*.5f*spacing);
                if(lip.y<.001f || carton.Contains(lip))return false;
            }
            if(Block(Table) || (gateClosed && Block(Gate)))return false;
            foreach(var b in fixtures)if(Block(b))return false;
            foreach(var b in placed)if(Mathf.Abs(b.center.z-tip.z)<1.3f && Block(b))return false;
            return true;
        }

        // Sample both the base and all six joints before accepting a new state.
        bool Solve(Vector3 tip,Quaternion rot,bool held,bool released,string phase,Frame prev,out Frame f)
        {
            f=default;
            if(!(tip.y>=.075f && tip.y<=1.6f && tip.z>=-1.48f && tip.z<depth &&
                 tip.x>=-2.02f && tip.x<=1.32f) || held && Quaternion.Angle(rot,Quaternion.identity)>.05f)return false;
            var pivot=new Vector3(tip.x,Mathf.Max(.35f,tip.y-.49f),tip.z-.57f);
            var local=new Pose(tip+rot*Vector3.up*.026f-pivot,rot);
            if(Arm.Solve(local,out var q)!=null)return false;
            for(int k=0;k<6;k++)if(Mathf.Abs(q[k]-prev.joints[k])>Arm.Dt*Arm.Rate)return false;
            var fk=Arm.FK(q,links);
            for(int k=0;k<6;k++)links[k]+=pivot;
            Vector3 actual=pivot+fk.position-fk.rotation*Vector3.up*.026f;
            if(Vector3.Distance(actual,tip)>.00015f)return false;
            f=new Frame{tip=actual,pivot=pivot,rotation=rot,joints=q,held=held,phase=phase,
                center=(held?actual-offset:released?Drop-offset:Pick)-Vector3.up*(Current.height*.0005f)};
            return Clear(f);
        }
        bool Move(Vector3 end,string phase,bool held=false,bool released=false,int wait=1)
        {
            var start=route[route.Count-1];
            int n=Mathf.Max(wait,Mathf.CeilToInt(Vector3.Distance(start.tip,end)/.019f),
                Mathf.CeilToInt(Mathf.Abs(end.y-start.tip.y)/.005f));
            for(int i=1;i<=n;i++)
            {
                if(!Solve(Vector3.Lerp(start.tip,end,(float)i/n),Quaternion.identity,held,released,phase,
                    route[route.Count-1],out var f))return false;
                route.Add(f);
            }
            return true;
        }
        bool Return()
        {
            if(!Move(Drop,"下放",true) || !Move(Drop,"释放",true,wait:9))return false;
            // Check the empty arm against the carton at its new location, before venting.
            int last=route.Count-1;
            for(int i=last-1;i>=0;i--)
            {
                var frame=route[i];
                if(!Solve(frame.tip,frame.rotation,false,true,"退出",route[route.Count-1],out var back))return false;
                route.Add(back);
            }
            return true;
        }
        bool Begin(float gap,Vector3 grip)
        {
            spacing=gap;offset=grip;
            route.Clear();route.Add(pose);
            return RailFeed.Seals(Current,grip.z,grip.x,gap) &&
                Move(Pick+grip,"对位") && Move(Pick+grip,"吸合",wait:9);
        }

        bool Through(float x,float bottom)
        {
            float y=bottom+Current.height*.001f;
            clearance=bottom;
            detour=Mathf.Abs(x-target.x)>.02f;
            if(!Move(new Vector3(X,y,Feed)+offset,"提箱",true) ||
                !Move(new Vector3(x,y,Feed)+offset,"横移",true))return false;
            if(detour)
            {
                if(goal<1.4f || !Move(new Vector3(x,y,1.12f)+offset,"绕障",true) ||
                    !Move(new Vector3(target.x,y,1.12f)+offset,"让行",true))return false;
            }
            return Move(new Vector3(target.x,y,goal)+offset,"进车",true) && Return();
        }
        bool Dispatch()
        {
            if(gateClosed)return false;
            if(book!=null)foreach(var skill in book.items)
                if(Replay(skill))
                {
                    mapped=skill;reused=true;
                    review=skill.length==Current.FeedLength && skill.width==Current.FeedWidth &&
                        skill.height==Current.height && skill.grams==Current.grams?"同规格复验通过":"跨规格复验通过";
                    return true;
                }
            float bottom=Mathf.Max(.46f,target.y+.075f);
            float gap=Current.training==CartonCase.WideTape?.11f:Gap;
            float shift=Current.training==CartonCase.Weighted?Current.FeedLength*.000054f:0;
            for(int lane=-1;lane<lanes;lane++)
            {
                float x=lane<0?target.x:Floor(lane).x;
                if(lane>=0 && (goal<1.4f || Mathf.Abs(x-target.x)<.01f))continue;
                if(Begin(gap,Vector3.forward*shift) && Through(x,bottom))return true;
            }
            return false;
        }

        public readonly List<Bounds> intrusions=new List<Bounds>();
        public bool FailSeal()
        {
            if(Finished || !AtHome || Hold || Current.training!=CartonCase.Normal)return false;
            boxes[Count]=Current.Sample(CartonCase.WideTape);
            edits++;Plan(slot);return true;
        }

        // A new obstacle is permitted only outside the currently occupied envelope.
        // Keep the live joint state and the validated prefix while searching the suffix.
        public bool Occupy()
        {
            if(Finished || manual || Hold || pose.phase=="退出" || pose.phase=="释放" ||
                (!AtHome && !pose.held) || pose.tip.z>goal-.65f)return false;
            var b=new Bounds(target+Vector3.up*.22f,new Vector3(.48f,.43f,.51f));
            intrusions.Add(b);fixtures.Add(b);edits++;
            if(AtHome){Plan();return true;}
            reused=false;candidate=null;
            if(route.Count>cursor+1)route.RemoveRange(cursor+1,route.Count-cursor-1);
            var choices=Candidates();
            foreach(int i in choices)
            {
                slot=i;Fits(i,out var dest);target=dest;
                for(int lane=-1;lane<lanes;lane++)
                {
                    if(route.Count>cursor+1)route.RemoveRange(cursor+1,route.Count-cursor-1);
                    bool ok=true;
                    for(int j=cursor-1;j>=0 && route[j].held;j--)
                    {
                        if(route[j].tip.z<=Feed+.01f)break;
                        if(!Move(route[j].tip,"退避",true)){ok=false;break;}
                    }
                    if(ok && Through(lane<0?target.x:Floor(lane).x,Mathf.Max(.46f,target.y+.075f)))return true;
                }
            }
            reason="无可行替代路径  请接管";
            return true;
        }

        // A newly closed door invalidates the unsent suffix. Do not drop a suspended carton.
        public bool GateEvent()
        {
            if(Finished || (Hold && !gateClosed) || pose.tip.z>-.42f || manual || pose.phase=="退出")return false;
            gateClosed=!gateClosed;
            if(AtHome)Plan();
            else if(gateClosed)reason="门区封闭  保持当前位姿";
            else reason=null;
            return true;
        }
    }
}

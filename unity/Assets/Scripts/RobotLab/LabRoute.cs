using System;
using UnityEngine;
using Item = ZhiZai.Robotics.PortalOrder.Item;

namespace ZhiZai.Robotics
{
    // The two fixtures retract before the portal moves. Sizes in world metres.
    public static class LabRoute
    {
        public static readonly Bounds Post=new Bounds(new Vector3(2.177f,.55f,-.13f),new Vector3(.11f,.3f,.08f));
        static readonly Bounds Closed=new Bounds(new Vector3(2.45f,.56f,-.13f),new Vector3(.85f,.32f,.055f));
        public static Bounds? Gate(int lane)
        {
            if(lane==0)return null;
            if(lane==1 || lane==2)return RailFeed.RaisedGate;
            if(lane==3)return Closed;
            throw new ArgumentOutOfRangeException(nameof(lane));
        }
        public static bool Probe(Item item,RailSkill s,int lane) =>
            RailFeed.Probe(item,s,Gate(lane),lane==2);

        // Retain the operator's path and change only the envelope needed at the bottleneck.
        static RailSkill Adapt(Item item,RailSkill s,int lane)
        {
            if(s.carry==null || s.carry.Length==0 || s.carry.Length>2048 || !s.Fits(item))return null;
            var copy=s.Copy();
            var points=new System.Collections.Generic.List<Vector3>();
            Vector3 previous=Vector3.zero;
            foreach(var next in s.carry)
            {
                if(!(next.z>=0 && next.z<=RailFeed.Travel && next.y>=0 && next.y<=.195f && Mathf.Abs(next.x)<=.055f))
                    return null;
                int steps=Math.Max(1,Mathf.CeilToInt(Mathf.Abs(next.z-previous.z)/.015f));
                if(points.Count+steps>2048)return null;
                for(int k=1;k<=steps;k++)points.Add(Vector3.Lerp(previous,next,(float)k/steps));
                previous=next;
            }
            copy.carry=points.ToArray();
            float half=item.FeedWidth*.0005f+.04f;
            for(int i=0;i<copy.carry.Length;i++)
            {
                var p=copy.carry[i];
                float distance=Mathf.Abs(RailFeed.StartZ+p.z-Post.center.z);
                float blend=1-Mathf.Clamp01((distance-half)/.15f);
                if(lane>0)p.y=Mathf.Max(p.y,.141f*blend);
                p.y=Mathf.Min(p.y,.889f-RailFeed.Table-item.height*.001f);
                if(lane==2)
                {
                    float center=Mathf.Lerp(2.51f,2.45f,p.z/RailFeed.Travel);
                    float required=Post.max.x+item.FeedLength*.0005f+.009f-center;
                    p.x=Mathf.Lerp(p.x,Mathf.Max(p.x,required),blend);
                }
                copy.carry[i]=p;
            }
            return Probe(item,copy,lane)?copy:null;
        }
        public static RailSkill Match(Item a,RailLibrary book,int lane)
        {
            for(int pass=0;pass<2;pass++)
                foreach(var s in book.items)
                {
                    bool exact=s.length==a.FeedLength && s.width==a.FeedWidth &&
                        s.height==a.height && s.grams==a.grams;
                    if(exact!=(pass==0) || !s.Fits(a))continue;
                    if(Probe(a,s,lane))return s;
                    var adjusted=Adapt(a,s,lane);
                    if(adjusted!=null)return adjusted;
                }
            return null;
        }
        public static RailSkill Find(Item a,RailLibrary book,int lane)
        {
            if(!RailFeed.Accepts(a) || lane==3)return null;
            var match=Match(a,book,lane);
            if(match!=null)return match;
            var candidate=new RailSkill{source="planner",generated=true,version=RailSkill.Version,
                carton=a.code,length=a.FeedLength,width=a.FeedWidth,height=a.height,grams=a.grams,
                lift=.09f,spacing=.096f,training=a.training};
            if(Probe(a,candidate,lane))return candidate;
            if(lane==0)return null;
            // Bound the search. Every candidate must include pickup, loaded travel, landing and return.
            foreach(float height in new[]{.14f,.148f,.17f,.19f})
            {
                if(RailFeed.Table+a.height*.001f+height>.89f)continue;
                candidate.crossHeight=height;
                for(int mm=0;mm<=55;mm+=5)
                {
                    candidate.side=mm*.001f;
                    if(Probe(a,candidate,lane))return candidate;
                    if(lane!=2)break;
                }
            }
            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using Item=ZhiZai.Robotics.PortalOrder.Item;

namespace ZhiZai.Robotics
{
    // Bay coordinates in metres. The mast travels behind the tool, facing +Z.
    public sealed partial class DirectLoad
    {
        public const float X=-1.70f,Feed=-1.08f,Gap=.096f,Pitch=.60f;
        public readonly List<Item> boxes=new List<Item>();
        public readonly List<Bounds> fixtures=new List<Bounds>(),placed=new List<Bounds>();
        public readonly List<string> deferred=new List<string>();
        public readonly List<int> reserved=new List<int>();
        readonly List<int> seats=new List<int>();
        readonly Dictionary<string,int> stops=new Dictionary<string,int>();
        readonly int capacity;
        public readonly float depth,width,height;
        readonly float doorTop;
        public readonly int truck,scenario,lanes,rows;
        public int total=>stops.Count;
        public int Count=>placed.Count;
        public int Stop=>stops[boxes[Count].code];
        public bool Finished=>Count==boxes.Count;
        public bool Hold=>reason!=null && !Finished;
        public string reason {get;private set;}
        public int layers,columns,detours,reuses,edits;
        public int slot {get;private set;}
        public Vector3 target {get;private set;}
        public float goal=>target.z;
        public Item Current=>boxes[Count];
        public int mass {get;private set;}
        public float lateral=>mass>0?moment/mass:0;
        float moment;
        static Vector3 Size(Item a)=>new Vector3(a.FeedWidth,a.height,a.FeedLength)*.001f;
        public Vector3 Floor(int seat)=>new Vector3((seat%lanes-(lanes-1)*.5f)*Pitch,0,depth-.32f-seat/lanes*Pitch);
        bool targetValid;
        public bool AtHome=>cursor==0 && !pose.held && !manual;
        public bool CanReserve=>!Finished && Count+1<boxes.Count;
        int pending=-1;
        public bool reserveNext=>pending>=0;
        public int Pending=>pending;

        public DirectLoad(PortalOrder order,int truck,int scenario,DirectBook book=null)
        {
            this.truck=truck;this.scenario=scenario;this.book=book;
            var v=order.vehicle;
            depth=v.length*.001f;width=v.width*.001f;height=v.height*.001f;capacity=v.capacity;
            lanes=Mathf.FloorToInt(width/Pitch);
            rows=Mathf.Max(0,Mathf.FloorToInt((depth-.62f)/Pitch+.0001f)+1);
            float door=v.door_width>0?Mathf.Min(width,v.door_width*.001f):width;
            float top=v.door_height>0?Mathf.Min(height,v.door_height*.001f):height;
            if(scenario==2)top=Mathf.Min(top,.57f);
            doorTop=top;
            for(int i=-1;i<=1;i+=2)
            {
                fixtures.Add(new Bounds(new Vector3(i*(width/2+.03f),height/2,depth/2),new Vector3(.06f,height,depth)));
                float post=(width-door)/2+.06f;
                fixtures.Add(new Bounds(new Vector3(i*(door+post)/2,height/2,0),new Vector3(post,height,.09f)));
            }
            fixtures.Add(new Bounds(new Vector3(0,height+.04f,depth/2),new Vector3(width,.08f,depth)));
            fixtures.Add(new Bounds(new Vector3(0,height+(top-height)/2+.05f,0),new Vector3(width,height-top+.1f,.09f)));
            fixtures.Add(new Bounds(new Vector3(0,height/2,depth+.03f),new Vector3(width,height,.06f)));
            if(scenario==1 && lanes>0)
            {
                fixtures.Add(new Bounds(Floor(0)+Vector3.up*.28f,new Vector3(.53f,.56f,.48f)));
                fixtures.Add(new Bounds(new Vector3(.3f,.63f,0),new Vector3(.45f,1.26f,.10f)));
            }
            foreach(var j in order.jobs)
                if(j.truck==truck && !j.done && !j.started)
                    foreach(var a in j.items)
                    {
                        stops.Add(a.code,j.stop);
                        if(!a.vacuum || !RailFeed.Accepts(a)){deferred.Add(a.code);continue;}
                        boxes.Add(a);
                    }
            SortPending();
            Plan();
        }

        void SortPending()
        {
            int start=Count+(AtHome?0:1);
            if(start>=boxes.Count)return;
            boxes.Sort(start,boxes.Count-start,Comparer<Item>.Create((a,b)=>{
                int c=stops[b.code].CompareTo(stops[a.code]);
                if(c==0)c=b.grams.CompareTo(a.grams);
                if(c==0)c=(b.length*b.width).CompareTo(a.length*a.width);
                return c==0?string.CompareOrdinal(a.code,b.code):c;
            }));
        }

        // Above any support, cumulative load must fit every carton underneath it.
        bool Fits(int seat,out Vector3 landing)
        {
            landing=Floor(seat);
            if(reserved.Contains(seat) || pending==seat)return false;
            int load=Current.grams,count=0;
            var dims=Size(Current);
            for(int i=Count-1;i>=0;i--)
            {
                if(seats[i]%lanes!=seat%lanes)continue;
                if(seats[i]>seat || stops[boxes[i].code]<Stop)return false;
                if(seats[i]!=seat)continue;
                if(++count>=3 || boxes[i].limit<load || boxes[i].grams<Current.grams ||
                    placed[i].size.x<dims.x || placed[i].size.z<dims.z)return false;
                if(count==1)landing.y=placed[i].max.y;
                load+=boxes[i].grams;
            }
            if(landing.y+dims.y>Mathf.Min(1.36f,height-.38f))return false;
            var bounds=new Bounds(landing+Vector3.up*dims.y*.5f,dims);
            foreach(var b in fixtures)if(bounds.Intersects(b))return false;
            return true;
        }

        List<int> Candidates()
        {
            var options=new List<int>();
            for(int i=0;i<rows*lanes;i++)if(Fits(i,out _))options.Add(i);
            float Cost(int i)=>i/lanes*10+(seats.Contains(i)?0:3)+Mathf.Abs(moment+Current.grams*Floor(i).x)/(mass+Current.grams);
            options.Sort((a,b)=>{int c=Cost(a).CompareTo(Cost(b));return c==0?a.CompareTo(b):c;});
            return options;
        }

        void Plan(int prefer=-1)
        {
            targetValid=false;approved=false;mapped=null;review=null;denied=null;
            cursor=0;route.Clear();reason=null;reused=false;candidate=null;manual=false;
            if(Finished){reason=Count==0?"没有可试装箱":"候选箱全部完成";return;}
            pose=Home();
            if(lanes<1 || depth>12.001f || rows==0 || mass+Current.grams>capacity)
            {reason="车厢或载重受限";return;}
            var choices=Candidates();
            if(prefer>=0 && choices.Remove(prefer))choices.Insert(0,prefer);
            if(choices.Count==0){reason="无合法支撑或空位";return;}
            foreach(int i in choices)
            {
                slot=i;Fits(i,out var dest);target=dest;targetValid=true;
                if(Dispatch())
                {
                    LogReuse();
                    return;
                }
                if(prefer>=0 || scenario==2 || gateClosed)break;
            }
            route.Clear();pose=Home();reason="路径受阻  请接管";
            LogReuse();
        }

        public bool Select(int seat)
        {
            if(!AtHome || Finished || seat<0 || seat>=lanes*rows || !Fits(seat,out _))return false;
            int prior=slot;
            Plan(seat);
            if(!Hold)return true;
            Plan(prior);return false;
        }
        public bool Zone(int seat)
        {
            if(!AtHome || Finished || seat<0 || seat>=lanes*rows || seats.Contains(seat))return false;
            if(seat==pending)pending=-1;
            if(!reserved.Remove(seat))reserved.Add(seat);
            Plan();return true;
        }
        public void ToggleReserve()
        {
            if(pending>=0){pending=-1;return;}
            if(!CanReserve)return;
            for(int i=0;i<lanes*rows;i++)
                if(i!=slot && !seats.Contains(i) && Fits(i,out _)){pending=i;return;}
        }

        // Trial-local manifest corrections never mutate the confirmed pallet order.
        public bool Revise(Item item,int stop,bool add)
        {
            if(item==null || string.IsNullOrWhiteSpace(item.code) ||
                !System.Text.RegularExpressions.Regex.IsMatch(item.code,@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,19}\z") ||
                stop<1 || stop>99 ||
                !item.vacuum || !RailFeed.Accepts(item) || item.limit<0 || item.limit>100000000)return false;
            int index=boxes.FindIndex(a=>a.code==item.code);
            if(add ? stops.ContainsKey(item.code) || total>=500 : index<Count+(AtHome?0:1))return false;
            if(add)boxes.Add(item.Sample(item.training));else boxes[index]=item.Sample(item.training);
            stops[item.code]=stop;edits++;
            SortPending();
            if(AtHome)Plan();
            return true;
        }

        public void Step()
        {
            if(Finished || Hold || Awaiting)return;
            if(sealing)
            {
                pose=route[++cursor];
                sealing=cursor<route.Count-1;
                return;
            }
            if(manual)return;
            pose=route[++cursor];
            if(cursor<route.Count-1)return;
            var a=Current;
            if(lesson!=null)RecordLesson();
            int stack=1;
            bool fresh=true;
            foreach(int s in seats){if(s==slot)stack++;if(s%lanes==slot%lanes)fresh=false;}
            if(fresh)columns++;
            layers=Mathf.Max(layers,stack);
            seats.Add(slot);placed.Add(new Bounds(pose.center,Size(a)));
            moment+=pose.center.x*a.grams;mass+=a.grams;
            if(reused)reuses++;
            if(detour)detours++;
            if(candidate!=null)book.Learn(candidate);
            if(pending>=0){reserved.Add(pending);pending=-1;}
            Plan();
        }
    }
}

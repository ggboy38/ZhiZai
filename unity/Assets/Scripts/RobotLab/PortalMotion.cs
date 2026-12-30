using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZhiZai.Robotics
{
    // Tool coordinates X/Y/Z are longitudinal/lateral/up in mm, yaw in degrees.
    // Encoder units are half millimetres or half degrees. Every move drives one axis.
    [Serializable] public sealed class PortalOrder
    {
        public string id,strategy,requested;
        public int count;
        public int feed_lane;
        public Truck vehicle;
        public Barrier[] walls;
        public Route[] routes;
        [Serializable] public sealed class Route { public int truck; public Stop[] steps; }
        [Serializable] public sealed class Stop { public int stop,boxes,pallets,grams; public float[] center; public string[] unload; }
        public Job[] jobs;
        [Serializable] public sealed class Truck { public int length,width,height,door_width,door_height,capacity; }
        [Serializable] public sealed class Barrier { public int left,right,low,high; }
        [Serializable] public sealed class Job
        {
            public string version,pallet;
            public int truck,detours,stop;
            public bool done;
            [NonSerialized] public bool started;
            public float dx,dy;
            public Item[] items;
            public Move[] moves;
        }
        [Serializable] public sealed class Move { public int axis,target; public string op; }
        [Serializable] public sealed class Item
        {
            public string code,support;
            public bool rotated,vacuum;
            public int limit;
            [NonSerialized] public CartonCase training;
            public Item Sample(CartonCase kind)
            {
                var copy=(Item)MemberwiseClone();
                copy.training=kind;
                return copy;
            }
            public float x,y,z;
            public int length,width,height,grams;
            public int FeedLength => rotated?width:length;
            public int FeedWidth => rotated?length:width;
        }
    }

    public sealed class PortalMotion
    {
        [Serializable] public sealed class Report
        {
            public string version="portal-1";
            public List<int> values=new List<int>();
        }
        public readonly Report report=new Report();
        public readonly PortalOrder.Job job;
        readonly PortalOrder order;
        readonly int number;
        static readonly int[] lo={100,-860,200,0,-1600,-26000},hi={5500,2860,4600,180,1600,0};
        readonly int[] q={4900,1000,520,0,0,0};
        public float X=>q[0]*.5f;
        public float Y=>q[1]*.5f;
        public float Z=>2400-q[2]*.5f;
        public float Angle=>q[3]*.5f;
        public float Side=>q[4]*.5f;
        public float Depth=>q[5]*.5f;
        public int index {get;private set;}
        public bool held {get;private set;}
        public bool docked {get;private set;}
        public string phase {get;private set;}="FEED";
        int step,speed,dwell;
        internal bool railZone;
        public bool NextGrip => step<job.moves.Length && job.moves[step].op=="grip";
        public PortalMotion(PortalOrder source,int i)
        {
            order=source;number=i;job=order.jobs[i];
            var v=source.vehicle;
            float clear=v.door_height>0 ? Math.Min(v.height,v.door_height) : v.height;
            foreach(var a in job.items)
                Check(a.z+a.height+30<=clear && a.x>=0 && a.x+a.length<=1200 &&
                    a.y>=0 && a.y+a.width<=1000,"DOOR OR DECK");
            Check(job.version=="portal-1" && job.items.Length>0 && job.moves.Length>0,"VERSION");
        }
        static void Check(bool ok,string msg) { if(!ok)throw new InvalidOperationException(msg); }
        // Prismatic vertical drive extends downwards from the 2400 mm bridge.
        static int Inverse(int axis,int target)
        {
            int value=axis==2?4800-target:target;
            Check(axis>=0 && axis<6 && value>=lo[axis] && value<=hi[axis],"JOINT LIMIT");
            return value;
        }

        void Sweep(float x,float y,float z,float angle)
        {
            // Exact translational swept box on each axis. The yaw zone uses a
            // conservative circumscribed square for the entire turn.
            float rx=70,ry=70,bottom=Math.Min(z,Z);
            if(held)
            {
                var a=job.items[index];
                bottom-=a.height;
                if(angle!=Angle || (angle!=0 && angle!=90))
                {
                    Check(x==2450 && y==500 && bottom>=450,"ROTATION ZONE");
                    rx=ry=.5f*Mathf.Sqrt(a.length*a.length+a.width*a.width);
                }
                else
                {
                    rx=.5f*(angle==0?a.FeedLength:a.FeedWidth);
                    ry=.5f*(angle==0?a.FeedWidth:a.FeedLength);
                }
            }
            float l=Math.Min(X,x)-rx,r=Math.Max(X,x)+rx,b=Math.Min(Y,y)-ry,t=Math.Max(Y,y)+ry;
            bool Hits(float u,float v,float w,float h)=>l<w && r>u && b<h && t>v;
            if(railZone)
            {
                // The R6 must be parked before this axis moves. Include column and parked tool envelopes.
                Check(bottom>=1250 || !Hits(2310,-850,3220,-590),"PARKED R6");
                Check(bottom>=430 || !Hits(2025,-158,2875,-102),"HANDOFF GUARD");
                Check(bottom>=400 || !Hits(2150,-1070,2870,-370),"FEED TABLE");
                Check(bottom>=350 || !Hits(2845,-1100,3315,900),"GROUND RAIL");
            }
            if(bottom<2000)
                foreach(var wall in order.walls)
                    Check(!Hits(wall.left,wall.low,wall.right,wall.high),"BARRIER");
            Check(bottom>=140 || !Hits(0,0,1200,1000),"PALLET");
            Check(bottom>=400 || !Hits(2000,50,2900,950),"CONVEYOR");
            for(int k=0;k<index;k++)
            {
                var a=job.items[k];
                Check(bottom>=a.z+a.height || !Hits(a.x,a.y,a.x+a.length,a.y+a.width),"STACK COLLISION");
            }
        }

        void Shuttle(int axis,float next)
        {
            Check(!held && index==job.items.Length && Z==2140 && X==2450 && Y==500,"SHUTTLE INTERLOCK");
            Check(axis==4 ? Depth==0 : Side==job.dy,"LANE");
            if(axis!=5)return;
            var v=order.vehicle;
            float doorWidth=v.door_width>0 ? Math.Min(v.width,v.door_width) : v.width;
            Check(next>=-v.length-380 && Mathf.Abs(Side)+520<=doorWidth*.5f,"TRUCK BOUNDS");
            if(next==job.dx)Check(next+1200<=-400,"TAIL OVERHANG");
            for(int k=0;k<number;k++)
            {
                var p=order.jobs[k];
                if(job.truck==p.truck && Mathf.Abs(Side-p.dy)<1040)
                    Check(Math.Min(next,Depth)>=p.dx+1240,"OCCUPIED");
            }
        }

        void Valve(string op)
        {
            Check(index<job.items.Length,"EMPTY FEED");
            var a=job.items[index];
            if(op=="grip")
            {
                Check(!held && X==2450 && Y==500 && Z==400+a.height && Angle==0 &&
                    a.grams>0 && a.grams<=25000 && a.width>=160 && a.length>=160,"NO SEAL");
                held=true;
                return;
            }
            Check(held && X==a.x+a.length*.5f && Y==a.y+a.width*.5f &&
                Z==a.z+a.height && Angle==(a.rotated?90:0),"RELEASE POSE");
            bool supported=a.support=="" && a.z==140;
            for(int k=0;k<index;k++)
            {
                var u=job.items[k];
                if(u.code==a.support && u.z+u.height==a.z && u.x<=a.x && u.y<=a.y &&
                   u.x+u.length>=a.x+a.length && u.y+u.width>=a.y+a.width)supported=true;
            }
            Check(supported,"UNSUPPORTED");
            held=false;index++;
        }

        public static void CheckInterlock(PortalOrder order)
        {
            var blocked=order.walls;
            order.walls=new[]{new PortalOrder.Barrier{left=1450,right=1700,low=-900,high=1900}};
            var test=new PortalMotion(order,0);
            bool stopped=false;
            try{while(!test.docked)test.Tick();}
            catch(InvalidOperationException e){stopped=e.Message=="BARRIER" && test.held && test.index==0;}
            finally{order.walls=blocked;}
            Check(stopped,"INTERLOCK FAILURE");
            Debug.Log("PORTAL_INTERLOCK_OK");
        }

        public void Tick()
        {
            Check(!docked && step<job.moves.Length && report.values.Count<100000,"INCOMPLETE");
            var m=job.moves[step];
            int k=m.axis,end=Inverse(k,m.target);
            if(m.op=="grip" || m.op=="release")
            {
                Check(k==2 && end==q[k],"VALVE TIMING");
                phase=m.op.ToUpperInvariant();
                if(++dwell==9){Valve(m.op);dwell=0;step++;}
            }
            else
            {
                Check(m.op=="move" || (m.op=="dock" && k==5),"OP");
                int delta=end-q[k],acc=k==3?1:8;
                Check(delta!=0,"ZERO MOVE");
                speed=Math.Min(speed+acc,k==3?6:80);
                while(speed>acc && speed*(speed+acc)/(2*acc)>Math.Abs(delta))speed-=acc;
                int next=q[k]+Math.Sign(delta)*Math.Min(speed,Math.Abs(delta));
                if(k<4)
                {
                    phase=held?"CARRY":"APPROACH";
                    Sweep(k==0?next*.5f:X,k==1?next*.5f:Y,k==2?2400-next*.5f:Z,k==3?next*.5f:Angle);
                }
                else {phase=k==4?"ALIGN":"LOAD TRUCK";Shuttle(k,next*.5f);}
                q[k]=next;
                if(next==end)
                {
                    step++;speed=0;
                    if(m.op=="dock")
                    {
                        Check(step==job.moves.Length && Depth==job.dx && Side==job.dy,"DOCK");
                        docked=true;
                    }
                }
            }
            report.values.Add(q[k]);
        }
    }
}

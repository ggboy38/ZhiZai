using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using Item = ZhiZai.Robotics.PortalOrder.Item;

namespace ZhiZai.Robotics
{
    public enum CartonCase { Normal, Offset, Weighted, WideTape, Fragile }

    [Serializable]
    public sealed class RailSkill
    {
        public string version,source,carton;
        public int length,width,height,grams;
        public CartonCase training;
        public Vector3[] carry;
        public float u,v,lift,spacing,crossHeight,side;
        public const string Version="r6-dual-infeed-1";

        public bool Fits(Item a) => training==a.training && version==Version && (source=="vr" || source=="desktop") &&
            !string.IsNullOrEmpty(carton) && grams>0 && grams<=6000 && Math.Abs((long)grams-a.grams)<=750 &&
            length>=160 && width>=160 && height>=80 && Mathf.Abs(length-a.FeedLength)<=100 &&
            Mathf.Abs(width-a.FeedWidth)<=100 && Mathf.Abs(height-a.height)<=100 &&
            Mathf.Abs(u)<=.08f && Mathf.Abs(v)<=.04f && lift>=.075f && lift<=.112f &&
            crossHeight>=0 && crossHeight<=.195f && Mathf.Abs(side)<=.06f &&
            spacing>=.064f && spacing<=.116f && RailFeed.Accepts(a) &&
            RailFeed.Seals(a,u*a.FeedLength*.001f,v*a.FeedWidth*.001f,spacing);

    }

    [Serializable]
    public sealed class RailLibrary
    {
        public List<RailSkill> items=new List<RailSkill>();
        static string FileName => Path.Combine(Application.persistentDataPath,RailSkill.Version+"-library.json");
        public static RailLibrary Read()
        {
            if(File.Exists(FileName))
            {
                var book=JsonUtility.FromJson<RailLibrary>(File.ReadAllText(FileName));
                if(book?.items==null || book.items.Exists(s=>s==null || s.version!=RailSkill.Version))
                    throw new InvalidDataException("INVALID R6 LIBRARY");
                return book;
            }
            var result=new RailLibrary();
            var legacy=Path.Combine(Application.persistentDataPath,RailSkill.Version+".json");
            if(File.Exists(legacy))result.Learn(JsonUtility.FromJson<RailSkill>(File.ReadAllText(legacy)));
            return result;
        }
        public void Learn(RailSkill s)
        {
            if(s==null || s.version!=RailSkill.Version)throw new InvalidDataException("INVALID R6 SKILL");
            items.RemoveAll(old=>old.length==s.length && old.width==s.width &&
                old.height==s.height && old.grams==s.grams && old.training==s.training);
            items.Insert(0,s);
        }
        public RailSkill Match(Item a)
        {
            // Exact dimensions and load first, then the most recent compatible templates.
            for(int pass=0;pass<2;pass++)
                foreach(var s in items)
                {
                    bool exact=s.length==a.FeedLength && s.width==a.FeedWidth &&
                        s.height==a.height && s.grams==a.grams;
                    if(exact==(pass==0) && RailFeed.Probe(a,s))return s;
                }
            return null;
        }
        internal void Save()
        {
            var temp=FileName+".tmp";
            File.WriteAllText(temp,JsonUtility.ToJson(this,true));
            if(File.Exists(FileName))File.Replace(temp,FileName,null);
            else File.Move(temp,FileName);
        }
    }

    // Ground axis feeds the portal at its existing pickup station. World metres, Y up.
    // The last 26 mm are the difference between R6's original and dual TCPs.
    public sealed class RailFeed
    {
        public enum Stage { Ready, Approach, Seal, Lift, Transfer, Lower, Vent, Retreat, Return, Clear }
        public const float StartZ=-.72f,EndZ=.5f,Table=.4f,BaseX=3.08f,BaseY=.35f;
        public static readonly Quaternion Facing=Quaternion.Euler(0,-90,0);
        public static readonly Vector3 Park=new Vector3(2.51f,.84f,StartZ);
        public static readonly Bounds Guard=new Bounds(new Vector3(2.45f,.215f,-.13f),new Vector3(.85f,.43f,.055f));
        static readonly Bounds[] Obstacles={
            Guard, new Bounds(new Vector3(2.45f,.2f,.5f),new Vector3(.9f,.4f,.9f)),
            new Bounds(new Vector3(2.51f,.2f,StartZ),new Vector3(.72f,.4f,.7f)),
            new Bounds(new Vector3(3.08f,.09f,-.1f),new Vector3(.43f,.18f,2))
        };
        public static bool Accepts(Item a) => a.grams>0 && a.grams<=6000 &&
            a.FeedLength>=160 && a.FeedLength<=550 && a.FeedWidth>=160 && a.FeedWidth<=480 &&
            a.height>=80 && a.height<=340;

        // Two 19 mm lips, a central 38 mm tape strip and a 6 mm rim reserve.
        public static bool Seals(Item a,float x,float z,float gap)
        {
            if(!Accepts(a) || !(gap>=.064f && gap<=.116f && Mathf.Abs(x)+.025f<=a.FeedLength*.0005f))return false;
            float left=z-gap*.5f,right=z+gap*.5f;
            if(a.training==CartonCase.Weighted && Mathf.Abs(x-a.FeedLength*.000054f)>a.FeedLength*.000018f)return false;
            float avoid=a.training==CartonCase.WideTape ? .052f : .038f;
            return left<=-avoid && right>=avoid && Mathf.Max(-left,right)+.025f<=a.FeedWidth*.0005f;
        }

        public readonly Item part;
        public Stage stage {get;private set;}
        public float slide {get;private set;}=StartZ;
        public float[] joints {get;private set;}
        public Pose tcp {get;private set;}=new Pose(Park,Facing);
        public bool held {get;private set;}
        public bool reused {get;private set;}
        public bool ready => stage==Stage.Clear;
        public float spacing {get;private set;}=.096f;
        public Vector3 Pivot => new Vector3(BaseX,BaseY,slide);
        public Vector3 Pick => new Vector3(part.training==CartonCase.Offset ? 2.546f : 2.51f,Table+part.height*.001f,StartZ);
        public Vector3 Place => new Vector3(2.45f,Pick.y,EndZ);
        public Vector3 Center => (held ? tcp.position-offset : stage>=Stage.Retreat ? Place : Pick)
            - Vector3.up*(part.height*.0005f);
        public float clearance {get;private set;}=.09f;
        public Bounds? obstruction;
        Vector3 offset;
        int segment;
        public bool StartOfTransfer => stage==Stage.Transfer && segment==0 && slide==StartZ;
        public float crossHeight {get;private set;}
        public float side {get;private set;}
        public static readonly Bounds RaisedGate=new Bounds(new Vector3(2.45f,.478f,-.13f),new Vector3(.85f,.096f,.055f));
        public Vector3 Waypoint(bool exit,float height,float shift) =>
            (exit?Place:Pick)+offset+new Vector3(shift,height,0);

        // Dry-run from the held pose, including the empty return. Step only replaces joints.
        public string ValidateRoute(float height,float shift)
        {
            if(!held || stage!=Stage.Transfer || segment!=0 || !(height>=clearance && height<=.195f) ||
                !(Mathf.Abs(shift)<=.06f))return "ROUTE LIMIT";
            var trial=(RailFeed)MemberwiseClone();
            trial.crossHeight=height;trial.side=shift;
            for(int k=0;k<700 && !trial.ready;k++)
            {
                string err=trial.Step();
                if(err!=null)return err;
            }
            return trial.ready?null:"ROUTE TIMEOUT";
        }
        public RailSkill AuthorRoute(float height,float shift,string source)
        {
            if(ValidateRoute(height,shift)!=null)return null;
            var s=new RailSkill{version=RailSkill.Version,source=source,carton=part.code,training=part.training,
                length=part.FeedLength,width=part.FeedWidth,height=part.height,grams=part.grams,
                u=offset.x*1000/part.FeedLength,v=offset.z*1000/part.FeedWidth,lift=clearance,
                spacing=spacing,crossHeight=height,side=shift};
            if(!s.Fits(part))return null;
            crossHeight=height;side=shift;
            return s;
        }

        int dwell;
        readonly Vector3[] links=new Vector3[6];

        public RailFeed(Item a)
        {
            part=a;
            if(!Accepts(a))throw new InvalidOperationException("R6 PAYLOAD");
            string error=Move(tcp,StartZ,true);
            if(error!=null)throw new InvalidOperationException(error);
        }

        static bool Overlap(Bounds a,Bounds b)
        {
            a.Expand(-.0002f);
            return a.Intersects(b);
        }

        string Collision(Pose tip,float rail,float[] q)
        {
            Vector3 origin=new Vector3(BaseX,BaseY,rail);
            var pose=Arm.FK(q,links);
            for(int k=0;k<6;k++)links[k]=origin+Facing*links[k];
            Vector3 point=origin+Facing*(pose.position-pose.rotation*Vector3.up*.026f);
            if(Vector3.Distance(point,tip.position)>.00015f)return "TCP ERROR";
            if(held && Quaternion.Angle(tip.rotation,Facing)>.1f)return "LOAD TILT";
            var box=new Bounds(held?point-offset-Vector3.up*(part.height*.0005f):Center,
                new Vector3(part.FeedLength,part.height,part.FeedWidth)*.001f);
            var bar=new Bounds(point+tip.rotation*Vector3.up*.073f,new Vector3(.09f,.053f,.18f));
            bool LinkHit(Bounds b) => Cell.Hits(origin,links[0],.075f,b) ||
                Cell.Hits(links[0],links[1],.052f,b) || Cell.Hits(links[1],links[2],.05f,b);
            if(LinkHit(box) || Overlap(bar,box))return "ARM / CARTON";
            var post=new Bounds(origin+Vector3.up*.105f,new Vector3(.13f,.21f,.13f));
            if(Cell.Hits(links[1],links[2],.05f,post) || Overlap(box,post))return "SELF CONTACT";
            for(int i=0;i<Obstacles.Length+(obstruction.HasValue?1:0);i++)
            {
                var b=i<Obstacles.Length?Obstacles[i]:obstruction.Value;
                if(LinkHit(b) || Overlap(bar,b) || Cell.Hits(links[2],point,.02f,b))return "ARM / FIXTURE";
                if(Overlap(box,b))return "CARTON / FIXTURE";
            }
            for(int i=-1;i<=1;i+=2)
            {
                Vector3 lip=point+tip.rotation*Vector3.right*(i*.5f*spacing);
                float lowest=lip.y-.019f*Vector3.Cross(tip.rotation*Vector3.up,Vector3.up).magnitude;
                if(lowest<box.max.y-.0001f)return "CUP PENETRATION";
            }
            return null;
        }

        // Validate before committing. Sample rail and TCP in lockstep, including manual input.
        string Move(Pose goal,float rail,bool init=false)
        {
            if(!(rail>=-.84f && rail<=.63f && goal.position.x>=2.36f && goal.position.x<=2.65f &&
                 goal.position.y>=.47f && goal.position.y<=.89f && Mathf.Abs(goal.position.z-rail)<=.16f))
                return "WORKSPACE";
            int n=init?1:Math.Max(1,Mathf.CeilToInt(Mathf.Max(Vector3.Distance(tcp.position,goal.position),
                Mathf.Abs(rail-slide),Quaternion.Angle(tcp.rotation,goal.rotation)*.002f)/.003f));
            float[] next=null;
            for(int j=1;j<=n;j++)
            {
                float t=(float)j/n,z=Mathf.Lerp(slide,rail,t);
                var p=new Pose(Vector3.Lerp(tcp.position,goal.position,t),Quaternion.Slerp(tcp.rotation,goal.rotation,t));
                var local=new Pose(Quaternion.Inverse(Facing)*(p.position+p.rotation*Vector3.up*.026f-
                    new Vector3(BaseX,BaseY,z)),Quaternion.Inverse(Facing)*p.rotation);
                string err=Arm.Solve(local,out next);
                if(err!=null)return err;
                if(!init)for(int k=0;k<6;k++)
                    if(Mathf.Abs(next[k]-joints[k])>Arm.Rate*Arm.Dt+.0001f)return "JOINT SPEED";
                err=Collision(p,z,next);
                if(err!=null)return err;
            }
            joints=next;tcp=goal;slide=rail;
            return null;
        }

        public string Guide(Pose desired,float gap)
        {
            if(stage!=Stage.Ready || held)return "NOT READY";
            if(!(gap>=.064f && gap<=.116f) || !(Quaternion.Angle(desired.rotation,Facing)<=25))return "ANGLE / GAP";
            float old=spacing;spacing=gap;
            string err=Move(new Pose(Vector3.MoveTowards(tcp.position,desired.position,.006f),
                Quaternion.RotateTowards(tcp.rotation,desired.rotation,1.5f)),StartZ);
            if(err!=null)spacing=old;
            return err;
        }

        // Constrain only the proposed pre-grasp. The arm still has to reach it via Guide.
        public bool AssistedTarget(out Pose goal,out float gap)
        {
            goal=tcp;
            var d=tcp.position-Pick;
            float width=part.FeedWidth*.001f,length=part.FeedLength*.001f;
            gap=Mathf.Clamp(spacing,.090f,Mathf.Min(.116f,width-.052f));
            if(part.training==CartonCase.Offset && Mathf.Abs(d.x)>.015f)return false;
            if(stage!=Stage.Ready || Mathf.Abs(d.x)>length*.22f || Mathf.Abs(d.z)>width*.22f ||
                d.y<0 || d.y>.16f || Quaternion.Angle(tcp.rotation,Facing)>16)return false;
            float margin=Mathf.Min(width*.039f,Mathf.Min(gap*.5f-.039f,(width-gap)*.5f-.026f));
            float x=Mathf.Clamp(d.x,-length*.077f,length*.077f);
            float z=Mathf.Clamp(d.z,-margin,margin);
            if(margin<0 || !Seals(part,x,z,gap))return false;
            goal=new Pose(Pick+new Vector3(x,Mathf.Clamp(d.y,.08f,.105f),z),Facing);
            return true;
        }

        public RailSkill Record(string source)
        {
            var delta=tcp.position-Pick;
            if(stage!=Stage.Ready || Quaternion.Angle(tcp.rotation,Facing)>8)return null;
            var skill=new RailSkill{version=RailSkill.Version,source=source,carton=part.code,training=part.training,
                length=part.FeedLength,width=part.FeedWidth,height=part.height,grams=part.grams,
                u=delta.x*1000/part.FeedLength,v=delta.z*1000/part.FeedWidth,lift=delta.y,spacing=spacing};
            return skill.Fits(part)?skill:null;
        }

        // Relative lateral displacement, height above the support and distance along the rail.
        public const float Travel=EndZ-StartZ;
        public Vector3 CarryPoint {get;private set;}
        public bool AtLanding => Travel-CarryPoint.z<=.055f && CarryPoint.y<=.04f && Mathf.Abs(CarryPoint.x)<=.03f;
        Vector3[] replay;
        int cursor;

        public Pose BoundGuide(Pose goal)
        {
            Vector3 d=goal.position-Pick;
            d.x=Mathf.Clamp(d.x,-part.FeedLength*.00015f,part.FeedLength*.00015f);
            d.z=Mathf.Clamp(d.z,-part.FeedWidth*.00015f,part.FeedWidth*.00015f);
            d.y=Mathf.Clamp(d.y,.025f,.119f);
            return new Pose(Pick+d,Quaternion.RotateTowards(Facing,goal.rotation,12));
        }
        public Vector3 BoundCarry(Vector3 p) => new Vector3(Mathf.Clamp(p.x,-.055f,.055f),
            Mathf.Clamp(p.y,0,Mathf.Min(.195f,.889f-Pick.y)),Mathf.Clamp(p.z,0,Travel));
        internal string Follow(Vector3 goal)
        {
            if(!held || stage!=Stage.Lift || !(Vector3.Distance(goal,BoundCarry(goal))<.00001f))
                return "CARRY LIMIT";
            float speed=part.training==CartonCase.Fragile?.007f:.014f;
            var next=Vector3.MoveTowards(CarryPoint,goal,speed);
            if(next.y<.045f && next.z>.055f && next.z<Travel-.055f)return "LIFT FIRST";
            var pos=Vector3.Lerp(Pick,Place,next.z/Travel)+offset+new Vector3(next.x,next.y,0);
            var error=Move(new Pose(pos,Facing),StartZ+next.z);
            if(error==null)CarryPoint=next;
            return error;
        }
        internal string ValidateLanding()
        {
            var trial=(RailFeed)MemberwiseClone();
            trial.Land();
            for(int i=0;i<500 && !trial.ready;i++)
            {
                string reason=trial.Step();
                if(reason!=null)return reason;
            }
            return trial.ready?null:"RETURN TIMEOUT";
        }
        internal void Land()
        {
            if(!held || !AtLanding || stage!=Stage.Lift)throw new InvalidOperationException("LANDING ZONE");
            stage=Stage.Lower;
        }

        public void Begin(RailSkill skill=null)
        {
            if(stage!=Stage.Ready)throw new InvalidOperationException("ALREADY STARTED");
            if(skill!=null)
            {
                if(!skill.Fits(part))throw new InvalidOperationException("SKILL MISMATCH");
                offset=new Vector3(skill.u*part.FeedLength,0,skill.v*part.FeedWidth)*.001f;
                spacing=skill.spacing;clearance=skill.lift;reused=true;
                if(skill.carry!=null && skill.carry.Length>0)replay=skill.carry;
            }
            else spacing=.096f;
            crossHeight=Mathf.Max(clearance,skill==null?0:skill.crossHeight);
            side=skill==null?0:skill.side;
            stage=Stage.Approach;
        }

        public string Step()
        {
            if(ready || stage==Stage.Ready)return "NOT RUNNING";
            if(stage==Stage.Seal || stage==Stage.Vent)
            {
                bool acquire=stage==Stage.Seal;
                if(Vector3.Distance(tcp.position-offset,acquire?Pick:Place)>.0001f ||
                    !Seals(part,offset.x,offset.z,spacing) || Quaternion.Angle(tcp.rotation,Facing)>.1f)
                    return "BAD SEAL";
                var problem=Collision(tcp,slide,joints);
                if(problem!=null)return problem;
                if(++dwell==(part.training==CartonCase.Fragile?18:9)){dwell=0;held=acquire;stage++;}
                return null;
            }
            if(stage==Stage.Lift && replay!=null)
            {
                string reason=Follow(replay[cursor]);
                if(reason!=null)return reason;
                if(CarryPoint==replay[cursor] && ++cursor==replay.Length)
                {
                    if(!AtLanding)return "INCOMPLETE CARRY";
                    Land();
                }
                return null;
            }
            Vector3 up=Vector3.up*clearance;
            Vector3 end;
            bool via=stage==Stage.Transfer && (crossHeight>clearance || side!=0);
            switch(stage)
            {
                case Stage.Approach:end=Pick+offset;break;
                case Stage.Lift:end=Pick+offset+up;break;
                case Stage.Transfer:
                    end=via && segment<2?Waypoint(segment==1,crossHeight,side):Place+offset+up;
                    break;
                case Stage.Lower:end=Place+offset;break;
                case Stage.Retreat:end=Place+offset+up;break;
                default:end=Park;break;
            }
            float distance=Vector3.Distance(tcp.position,end);
            float speed=stage==Stage.Transfer || stage==Stage.Return?.014f:.005f;
            if(held && part.training==CartonCase.Fragile)speed*=.55f;
            float f=distance<=speed?1:speed/distance;
            float z=stage==Stage.Transfer || stage==Stage.Lower || stage==Stage.Retreat ? EndZ : StartZ;
            if(via && segment==0)z=StartZ;
            var next=new Pose(Vector3.Lerp(tcp.position,end,f),Quaternion.RotateTowards(tcp.rotation,Facing,1.5f));
            var err=Move(next,Mathf.Lerp(slide,z,f));
            if(err==null && f==1 && Quaternion.Angle(next.rotation,Facing)<.1f)
            {
                if(via && segment<2)segment++;
                else stage++;
            }
            return err;
        }

        public static bool Probe(Item item,RailSkill skill,Bounds? barrier=null)
        {
            if(skill==null || !skill.Fits(item))return false;
            if(skill.carry!=null && skill.carry.Length>2048)return false;
            var trial=new RailFeed(item){obstruction=barrier};
            trial.Begin(skill);
            for(int i=0;i<3000 && !trial.ready;i++)if(trial.Step()!=null)return false;
            return trial.ready;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ZhiZai.Robotics
{
    public enum Phase { Ready, Manual, Replay, Paused, Success, Failed }

    [Serializable] public sealed class State
    {
        public float[] q, tcp, cargo;
        public bool held;
        public static float[] Pack(Pose p) => new[]{p.position.x,p.position.y,p.position.z,
            p.rotation.x,p.rotation.y,p.rotation.z,p.rotation.w};
        public static Pose PoseOf(float[] a) => new Pose(new Vector3(a[0],a[1],a[2]),
            new Quaternion(a[3],a[4],a[5],a[6]));
        public State(Cell cell)
        {
            q=cell.joints;
            tcp=Pack(cell.tool);
            cargo=Pack(cell.current.pose);
            held=cell.holding;
        }
    }
    [Serializable] public sealed class Frame
    {
        public int step, input_seq;
        public double time, input_time;
        public bool grip, trigger, fine, tracked;
        public float[] hand,command;
        public string op,owner,fault;
        public State after;
    }
    [Serializable] public sealed class Marker
    {
        public int step;
        public double time;
        public string name;
    }
    [Serializable] public sealed class Clip
    {
        public string id,source,operator_id,mode,outcome;
        public Job task;
        public State initial;
        public List<Frame> frames=new List<Frame>();
        public List<Marker> events=new List<Marker>();
        public State Before(int i)=>i==0?initial:frames[i-1].after;
    }
    public sealed class Session
    {
        public readonly Cell cell;
        public readonly Clip clip;
        public readonly Clutch clutch=new Clutch();
        public Phase phase=Phase.Manual;
        public string status="READY";
        bool rejected;
        public Session(Job task,string mode,string source,string actor)
        {
            cell=new Cell(task);
            clip=new Clip {id=Guid.NewGuid().ToString("N"),task=task,mode=mode,source=source,
                operator_id=actor,initial=new State(cell),outcome="open"};
        }
        public void Mark(string name)
        {
            clip.events.Add(new Marker {name=name,step=clip.frames.Count,time=Time.realtimeSinceStartupAsDouble});
        }
        public void Pause(string reason)
        {
            if(phase!=Phase.Manual)return;
            Mark(reason);clutch.Release();phase=Phase.Paused;status=reason;
        }
        public void Resume()
        {
            if(phase!=Phase.Paused)return;
            Mark("resume");clutch.Release();phase=Phase.Manual;status="RESUMED";
        }
        public void End(string outcome)
        {
            if(clip.outcome!="open")return;
            clip.outcome=outcome;
            phase=cell.done?Phase.Success:Phase.Failed;
            status=outcome;
            Mark(outcome);
        }
        public void Step(Frame f,string op,Pose target)
        {
            if(phase!=Phase.Manual)throw new InvalidOperationException("Inactive session");
            f.step=clip.frames.Count;
            f.time=Time.realtimeSinceStartupAsDouble;
            f.command=State.Pack(target);
            f.op=op;
            string error;
            switch(op)
            {
                case "move": error=cell.Move(target);break;
                case "hold": error=null;break;
                case "close": case "open":
                    error=(op=="open")!=cell.holding?"GRIP_STATE":cell.Toggle();break;
                default:throw new ArgumentException(op);
            }
            f.after=new State(cell);
            if(error!=null)
            {
                if(op=="close"||op=="open")rejected=true;
                f.fault=error;
                status=error;
                clutch.Release();
            }
            else
            {
                f.fault=string.Empty;
                if(op!="hold")status=cell.holding?"HELD":"FREE";
            }
            clip.frames.Add(f);
            if(cell.done)End(rejected?"corrected":"success");
            else if(clip.frames.Count>=5400)End("failed");
        }
    }

    public static class StudioCheck
    {
        static void Require(bool test,string message)
        {
            if(!test)throw new InvalidOperationException("STUDIO_CHECK "+message);
        }
        public static Clip Exercise(Job j)
        {
            var s=new Session(j,"formal","script","regression");
            var c=s.cell;
            void Act(string op,Pose pose,string expected="")
            {
                s.Step(new Frame{owner="script",input_seq=s.clip.frames.Count,trigger=op=="close"||op=="open"},op,pose);
                Require(s.clip.frames[s.clip.frames.Count-1].fault==expected,j.id+" "+s.status+" "+pose.position);
            }
            void Move(Vector3 p,Quaternion r)
            {
                for(int n=0;n<300;n++)
                {
                    if(Vector3.Distance(c.tool.position,p)<.00008f && Quaternion.Angle(c.tool.rotation,r)<.08f)return;
                    Act("move",new Pose(Vector3.MoveTowards(c.tool.position,p,.008f),
                        Quaternion.RotateTowards(c.tool.rotation,r,1.6f)));
                }
                throw new InvalidOperationException("Jog limit");
            }
            var flat=Quaternion.identity;
            var pick=c.Dock.position;
            var high=new Vector3(pick.x,.385f,pick.z);
            Move(high,flat);
            if(j.kind=="correct")
            {
                Move(pick+Vector3.up*.009f,Quaternion.Euler(10,0,0));
                Act("close",c.tool,"ALIGN_CUP");
                Require(!c.holding,"false attachment");
                Move(pick+Vector3.up*.009f,flat);
            }
            Move(pick,flat);
            Act("close",c.tool);
            if(j.barrier)
            {
                Move(new Vector3(pick.x,.19f,pick.z),flat);
                var old=c.tool;
                Act("move",new Pose(new Vector3(0,.19f,pick.z),flat));
                for(int n=0;n<100 && s.clip.frames[s.clip.frames.Count-1].fault=="";n++)
                {
                    old=c.tool;
                    s.Step(new Frame{owner="script",input_seq=s.clip.frames.Count},"move",
                        new Pose(Vector3.MoveTowards(old.position,new Vector3(0,.19f,pick.z),.006f),flat));
                }
                Require(s.status=="PAYLOAD_BARRIER" && old.position==c.tool.position,"blocked drift "+s.status);
            }
            Move(high,flat);
            var end=c.Dock;
            Move(new Vector3(end.position.x,.385f,end.position.z),flat);
            if(j.kind=="orient")
            {
                Move(end.position,flat);
                Act("open",c.tool,"ALIGN_SLOT");
                Move(end.position+Vector3.up*.06f,flat);
            }
            Move(end.position+Vector3.up*.06f,end.rotation);
            Move(end.position,end.rotation);
            Act("open",c.tool);
            Require(c.done && !c.holding,"release");
            return s.clip;
        }
        public static void Run()
        {
            IndustrialModel.Load();
            for(int i=0;i<4;i++)
            {
                var job=Job.Sample(i);
                var a=Exercise(job);
                var b=new Session(job,"formal","script","regression");
                b.Pause("tracking_lost");
                b.Resume();
                foreach(var f in a.frames)
                {
                    b.Step(new Frame{owner="script"},f.op,State.PoseOf(f.command));
                    var replay=b.clip.frames[f.step];
                    Require(f.fault==replay.fault && f.after.held==replay.after.held &&
                        Vector3.Distance(State.PoseOf(f.after.cargo).position,b.cell.current.pose.position)<.0001f,"replay");
                }
                Require(b.cell.done,"terminal");
                Debug.Log("STUDIO_OK "+job.id+" "+a.frames.Count);
            }
        }
    }
}

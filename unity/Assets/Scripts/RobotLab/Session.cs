using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ZhiZai.Robotics
{
    [Serializable] public sealed class Frame
    {
        public int tick;
        public string op, fault, held, owner;
        public float[] q, tcp, command, cargo;
        public static float[] Pack(Pose p) => new[]{p.position.x,p.position.y,p.position.z,
            p.rotation.x,p.rotation.y,p.rotation.z,p.rotation.w};
        public static Pose Read(float[] a)
        {
            if (a==null || a.Length!=7 || Array.Exists(a,x=>!(Mathf.Abs(x)<3)))
                throw new FormatException("BAD_POSE");
            var r=new Quaternion(a[3],a[4],a[5],a[6]);
            if (Mathf.Abs(Quaternion.Dot(r,r)-1)>.001f) throw new FormatException("BAD_ROTATION");
            return new Pose(new Vector3(a[0],a[1],a[2]),r);
        }
        static bool Same(float[] a,float[] b)
        {
            if (a==null || b==null || a.Length!=b.Length) return false;
            for(int i=0;i<a.Length;i++) if (!(Mathf.Abs(a[i]-b[i])<.0002f)) return false;
            return true;
        }
        public bool Matches(Frame f) => f.held==held && f.fault==fault &&
            Same(f.q,q) && Same(f.tcp,tcp) && Same(f.cargo,cargo);
    }

    [Serializable] public sealed class Result
    {
        public string id, plan_id, layout, version, mode, reason;
        public int ticks, blocks, placed, takeovers;
        public float path_m;
        public bool success;
    }

    [Serializable] public sealed class Clip
    {
        public Result result;
        public List<Frame> frames=new List<Frame>();
    }

    public enum Phase { Ready, Manual, Auto, Assist, Replay, Paused, Success, Failed }

    public sealed class Session
    {
        public const int MaxTicks=5400;
        public readonly Cell cell;
        public readonly string plan;
        public Phase phase {get; private set;}
        public string status {get; private set;}="READY";
        public Clip clip {get; private set;}
        public Action<Clip> finished;
        public int ticks => clip?.result.ticks ?? 0;
        public bool running => phase==Phase.Manual || phase==Phase.Replay || phase==Phase.Auto;
        public readonly Clutch clutch=new Clutch();
        Phase previous;
        Clip replay;

        public Session(Cell c,string key) {cell=c;plan=key;}

        public void Reset()
        {
            if (clip!=null && phase!=Phase.Success && phase!=Phase.Failed) End("ABORTED");
            clutch.Release();
            cell.Reset(); clip=replay=null; phase=Phase.Ready; status="READY";
        }

        public void Begin(string mode)
        {
            if (phase!=Phase.Ready) return;
            clip=new Clip { result=new Result {
                id=Guid.NewGuid().ToString("N"),plan_id=plan,layout=cell.layout,
                version=cell.config.version,mode=mode,reason=""
            }};
            phase=mode=="replay" ? Phase.Replay : mode=="auto" ? Phase.Auto : Phase.Manual;
            status="RUNNING";
        }

        public void Pause(bool resume=false)
        {
            clutch.Release();
            if (resume && phase==Phase.Paused) {phase=previous;status="RESUMED";}
            else if (running) {previous=phase;phase=Phase.Paused;status="PAUSED";}
        }

        internal void NeedHelp()
        {
            if(phase!=Phase.Auto)return;
            status="NO_VALID_ROUTE";phase=Phase.Assist;clutch.Release();
        }

        public void Take(string mode)
        {
            if (phase!=Phase.Auto && phase!=Phase.Assist &&
                !(phase==Phase.Paused && previous==Phase.Auto)) return;
            phase=Phase.Manual; clutch.Release(); status="MANUAL";
            clip.result.mode=mode;
            clip.result.takeovers++;
        }

        public void Stop()
        {
            if (running || phase==Phase.Assist || phase==Phase.Paused)
                End(phase==Phase.Assist ? status : "STOPPED");
        }

        void End(string error)
        {
            phase=error==null ? Phase.Success : Phase.Failed;
            clutch.Release();
            status=error??"PLACEMENT VERIFIED";
            clip.result.success=error==null;
            clip.result.reason=error??"";
            finished?.Invoke(clip);
        }

        public void Play(Clip source)
        {
            var r=source?.result;
            if (r==null || !r.success || source.frames==null || r.ticks!=source.frames.Count ||
                r.ticks<1 || r.ticks>MaxTicks || r.layout!=cell.layout ||
                r.version!=cell.config.version || r.plan_id!=plan) throw new FormatException("WRONG_CLIP");
            for(int i=0;i<r.ticks;i++)
            {
                Frame f=source.frames[i];
                if (f==null || f.tick!=i || !Arm.Legal(f.q) ||
                    (f.op!="hold" && f.op!="move" && f.op!="close" && f.op!="open"))
                    throw new FormatException("BAD_FRAME");
                Frame.Read(f.command); Frame.Read(f.tcp);
            }
            Reset();
            replay=source; Begin("replay");
        }

        public void Advance(string op,Pose target)
        {
            if (!running) return;
            if (ticks>=MaxTicks) { End("TIME_LIMIT"); return; }
            var r=clip.result;
            Frame expected=null;
            if (phase==Phase.Replay)
            {
                expected=replay.frames[ticks]; target=Frame.Read(expected.command); op=expected.op;
            }
            string err=null;
            switch (op)
            {
                case "move": err=cell.Move(target); break;
                case "close": case "open":
                    err=(op=="close")==cell.holding ? "GRIP_STATE" : cell.Toggle();
                    break;
                case "hold": break;
                default: End("BAD_COMMAND"); return;
            }
            cell.Tick();
            var cargo=new float[cell.items.Length*7];
            for(int i=0;i<cell.items.Length;i++)
                Frame.Pack(cell.items[i].pose).CopyTo(cargo,i*7);
            var f=new Frame {tick=r.ticks++,command=Frame.Pack(target),q=cell.joints,
                tcp=Frame.Pack(cell.tool),held=cell.holding?cell.current.code:"",
                op=op,fault=err??"",cargo=cargo,owner=phase==Phase.Auto?"auto":r.mode};
            clip.frames.Add(f);
            r.placed=cell.index; r.path_m=cell.distance;
            if (err!=null) {r.blocks++; status=err; clutch.Release();}
            else if (op!="hold") status="OK";
            if (expected!=null && (!expected.Matches(f) || cell.done!=(ticks==replay.frames.Count)))
            { End("REPLAY_DIVERGED");return; }
            if (err!=null && phase==Phase.Auto) phase=Phase.Assist;
            if (cell.done) End(null);
        }
    }

    public static class Archive
    {
        public static string Root => Path.Combine(Application.persistentDataPath,"robot-cell");
        public static string Store(Clip clip)
        {
            Directory.CreateDirectory(Root);
            var path=Path.Combine(Root,clip.result.id+".json");
            File.WriteAllText(path+".tmp",JsonUtility.ToJson(clip));
            File.Move(path+".tmp",path);
            return path;
        }

        public static Clip Read(string file)
        {
            if (new FileInfo(file).Length>12000000) throw new FormatException("SIZE_LIMIT");
            return JsonUtility.FromJson<Clip>(File.ReadAllText(file));
        }
    }
}

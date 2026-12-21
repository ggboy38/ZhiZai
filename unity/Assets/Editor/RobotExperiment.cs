using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using ZhiZai.Robotics;

// Editor-only experiment. No Python, weights or datasets in the player.
public static class RobotExperiment
{
    [Serializable] public sealed class Layer
    {
        public float[] w,b;
        public float[] Run(float[] x,bool hidden)
        {
            if (w.Length!=x.Length*b.Length) throw new FormatException("policy shape");
            var y=(float[])b.Clone();
            for(int i=0;i<y.Length;i++)
            {
                for(int j=0;j<x.Length;j++) y[i]+=x[j]*w[i*x.Length+j];
                if(hidden) y[i]=Mathf.Max(0,y[i]);
            }
            return y;
        }
    }
    [Serializable] public sealed class Network { public Layer[] layers; public string version; }
    [Serializable] public sealed class Fixture { public string id; }
    static string Dir => Path.GetFullPath("../local-data/bc");
    static string Key => JsonUtility.FromJson<Fixture>(Resources.Load<TextAsset>("CellPlan").text).id;
    static Session New(string layout) => new Session(RobotTest.Sample(layout),Key);

    public static void Collect()
    {
        Directory.CreateDirectory(Dir);
        foreach (var layout in new[]{"plain","guard","east","west"})
        {
            var s=New(layout);
            if (layout=="guard") RobotTest.Obstacle(s);
            else
            {
                var planner=new Planner();
                s.Begin("auto");
                while (s.running) planner.Step(s);
            }
            RobotTest.Expect(s.phase==Phase.Success,"expert "+layout);
            File.WriteAllText(Path.Combine(Dir,layout+".json"),JsonUtility.ToJson(s.clip));
            Debug.Log("BC_EXPERT "+layout+" "+s.ticks);
        }
    }

    static void Act(Session s,Network model)
    {
        var c=s.cell;
        var p=c.tool;
        if (c.settling>0) {s.Advance("hold",p);return;}
        var a=c.current.Contact(false);
        var b=c.current.Contact(true);
        var x=c.joints.Concat(Frame.Pack(p)).Concat(new[]{a.x,a.y,a.z,b.x,b.y,b.z,
            c.holding?1f:0f,c.guarded?1f:0f}).ToArray();
        for(int i=0;i<model.layers.Length;i++) x=model.layers[i].Run(x,i+1<model.layers.Length);
        if(x.Length!=9 || Array.Exists(x,n=>float.IsNaN(n)||float.IsInfinity(n)))
            throw new FormatException("policy output");
        if(x[7]>x[6] && x[7]>x[8]) s.Advance("close",p);
        else if(x[8]>x[6]) s.Advance("open",p);
        else
        {
            p.position+=Vector3.ClampMagnitude(new Vector3(x[0],x[1],x[2])*.006f,.01f);
            var v=Vector3.ClampMagnitude(new Vector3(x[3],x[4],x[5])*.025f,.04f);
            if(v.magnitude>1e-6f) p.rotation=Quaternion.AngleAxis(v.magnitude*Mathf.Rad2Deg,v.normalized)*p.rotation;
            s.Advance("move",p);
        }
    }

    public static void Evaluate()
    {
        var net=JsonUtility.FromJson<Network>(File.ReadAllText(Path.Combine(Dir,"network.json")));
        var policy=New("west");
        RobotTest.Expect(net.version==policy.cell.config.version,"policy version");
        policy.Begin("policy");
        while(policy.running && policy.ticks<1500 && policy.clip.result.blocks==0)
            Act(policy,net);
        var baseline=New("west");baseline.Begin("auto");
        var planner=new Planner();
        while(baseline.running) planner.Step(baseline);
        var reuse=New("west");
        try
        {
            reuse.Play(Archive.Read(Path.Combine(Dir,"plain.json")));
            throw new Exception("Expected layout check");
        }
        catch(FormatException e){RobotTest.Expect(e.Message=="WRONG_CLIP","reuse gate");}
        Debug.Log($"BC_TEST west planner={baseline.phase} replay=WRONG_CLIP " +
            $"policy={policy.phase} ticks={policy.ticks} placed={policy.cell.index} " +
            $"reason={(policy.ticks==1500?"BUDGET":policy.status)}");
    }
}

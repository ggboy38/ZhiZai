using UnityEngine;

namespace ZhiZai.Robotics
{
    // Online Cartesian waypoints derived from the current parcel. Advance
    // only on measured arrival, never on an elapsed animation time.
    public sealed class Planner
    {
        public enum Stage { Approach, Descend, Seal, Lift, Transfer, Lower, Vent, Verify, Retreat }
        public Stage stage {get; private set;}
        Vector3 retreat;
        public void Step(Session s)
        {
            if (s.phase!=Phase.Auto) return;
            var c=s.cell;
            var b=c.current;
            Vector3 high(Vector3 p) => new Vector3(p.x,c.stacked ? b.travel : c.config.travel,p.z);
            Vector3 source=b.Contact(false),target=b.Contact(true);
            switch(stage)
            {
                case Stage.Seal:
                    s.Advance("close",c.tool);if(c.holding) stage=Stage.Lift;return;
                case Stage.Vent:
                    retreat=high(target);
                    s.Advance("open",c.tool);if(!c.holding) stage=Stage.Verify;return;
                case Stage.Verify:
                    s.Advance("hold",c.tool);if(c.settling==0) stage=Stage.Retreat;return;
            }
            Vector3 goal=stage switch {
                Stage.Approach or Stage.Lift => high(source),
                Stage.Descend => source, Stage.Transfer => high(target),
                Stage.Lower => target, _ => retreat
            };
            Pose p=new Pose(Vector3.MoveTowards(c.tool.position,goal,.006f),Quaternion.identity);
            s.Advance("move",p);
            if(s.phase==Phase.Auto && Vector3.Distance(c.tool.position,goal)<.0001f)
                stage=stage==Stage.Retreat ? Stage.Approach : stage+1;
        }
    }

    public sealed partial class RobotLab
    {
        Planner planner;
        void StartAuto()
        {
            if (sim.phase!=Phase.Ready) return;
            planner=new Planner();
            sim.Begin("auto");
        }
        void AutoStep()
        {
            planner.Step(sim);
            if (sim.phase==Phase.Assist) message=planner.stage+" / TAKE";
        }
    }
}

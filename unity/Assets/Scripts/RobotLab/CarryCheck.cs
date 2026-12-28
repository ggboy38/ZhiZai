#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;

namespace ZhiZai.Robotics
{
    // Synthetic poses only. Do not read or overwrite the operator's library.
    public static class CarryCheck
    {
        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("CARRY_FAIL "+message);
        }
        public static void Run()
        {
            var order=JsonUtility.FromJson<PortalOrder>(Resources.Load<TextAsset>("DockPractice").text);
            Require(PortalRunner.ResumeSample(true,true,false,false,false) &&
                !PortalRunner.ResumeSample(false,true,false,false,false) &&
                !PortalRunner.ResumeSample(true,true,true,false,false),"stale command");
            var clutch=new Clutch();
            clutch.Map(Pose.identity,Pose.identity);
            clutch.Release();
            Require(clutch.Map(new Pose(Vector3.one,Quaternion.identity),Pose.identity).position==Vector3.zero,"jump");
            var book=new RailLibrary();
            var c=new DockCycle(new PortalMotion(order,0),book){waiting=true,manual=true,gateQueued=true};
            c.Advance();
            var f=c.feed;
            var goal=new Pose(f.Pick+Vector3.up*.09f,RailFeed.Facing);
            for(int i=0;i<90;i++)Require(f.Guide(goal,.096f)==null,"approach");
            var far=goal;far.position+=new Vector3(-2,2,2);
            for(int i=0;i<40;i++)Require(f.Guide(f.BoundGuide(far),.096f)==null,"workspace");
            for(int i=0;i<70;i++)Require(f.Guide(goal,.096f)==null,"recover");
            Require(c.Assist("desktop")==null && !c.Preview,"grip");
            for(int i=0;i<100 && !c.Carrying;i++)c.Advance();
            Require(c.Carrying && f.held && c.GateRaised,"seal");
            var start=f.Center;
            for(int i=0;i<30;i++)c.Advance();
            Require(start==f.Center && c.Drop()!=null && book.items.Count==0,"hold");
            string MoveTo(Vector3 target)
            {
                for(int i=0;i<250;i++)
                {
                    var before=f.Center;
                    var error=c.Drag(target);
                    if(error!=null){Require(before==f.Center && f.held,"rollback");return error;}
                    Require(Vector3.Distance(before,f.Center)<.017f && Arm.Legal(f.joints),"speed");
                    if(Vector3.Distance(f.CarryPoint,target)<.0001f)return null;
                }
                return "TIMEOUT";
            }
            Require(MoveTo(new Vector3(0,.08f,0))==null,"lift");
            Require(MoveTo(new Vector3(0,.08f,.7f))=="CARTON / FIXTURE","collision");
            Require(c.Drop()!=null && c.portal.report.values.Count==0,"premature release");
            Require(MoveTo(new Vector3(.01f,.147f,f.CarryPoint.z))==null,"recover height");
            Require(MoveTo(new Vector3(.01f,.147f,RailFeed.Travel))==null,"transfer");
            Require(c.Drop()!=null,"high release");
            Require(MoveTo(new Vector3(.005f,.02f,RailFeed.Travel-.01f))==null,"lower");
            Require(c.Drop()==null && f.held && book.items.Count==0,"release");
            for(int i=0;i<700 && c.Active;i++)c.Advance();
            Require(c.transfers==1 && !f.held && book.items.Count==1,"save");
            var replay=JsonUtility.FromJson<RailLibrary>(JsonUtility.ToJson(book));
            var skill=replay.Match(f.part);
            Require(skill!=null && skill.carry.Length>10,"load");
            var copy=new DockCycle(new PortalMotion(order,0),replay){gateQueued=true};
            for(int i=0;i<3000 && copy.transfers==0;i++)copy.Advance();
            Require(copy.reuses==1 && copy.transfers==1 && !copy.RouteHold,"replay");
            skill.carry[2]=new Vector3(0,-1,0);
            Require(replay.Match(f.part)==null,"invalid trail");
            Debug.Log("CARRY_OK simulated clamp / hold / block / recover / land / save / replay / reject");
        }
    }
}
#endif

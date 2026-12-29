using UnityEngine;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalRunner
    {
        DirectLoad direct;
        int eye;
        bool trialRunning;
        readonly string[] trials={"标准车厢","占位与挡板","低门封闭"};
        void Trial(int scenario)
        {
            if(!running || trialRunning || view.HasSwap || labOpen)return;
            Go(0);paused=true;accumulator=0;
            direct=view.OpenBay(motion.job.truck,scenario);
            eye=0;
            if(xr)BayEye();
        }
        void BayEye()
        {
            float z=eye==0?-1.95f:eye==1?direct.depth*.5f-1:direct.depth-2;
            origin.position=PortalView.Bay+new Vector3(-.68f,0,z);
        }
        void LeaveTrial()
        {
            trialRunning=false;direct=null;accumulator=0;
            view.CloseBay();Go(0);
        }
        void TrialControl(bool play,bool change,bool exit,bool next,bool reserve)
        {
            if(exit){LeaveTrial();return;}
            if(change && !trialRunning){Trial((direct.scenario+1)%3);return;}
            if(next){eye=(eye+1)%(xr?3:2);if(xr)BayEye();}
            if(play && !direct.Finished)trialRunning=!trialRunning;
            if(reserve && direct.CanReserve){direct.reserveNext=!direct.reserveNext;Pulse(.2f);}
        }
        void DrawTrial()
        {
            if(trialRunning)
            {
                accumulator+=Mathf.Min(.1f,Time.unscaledDeltaTime)*30*speed;
                while(accumulator>=1 && !direct.Finished){direct.Step();accumulator--;}
                if(direct.Finished){trialRunning=false;accumulator=0;}
            }
            view.DrawBay(direct,eye==1);DockStatus();
        }
        string TrialText()
        {
            var s=direct;
            string phase=s.Finished?s.reason:(trialRunning?s.pose.phase:"已暂停")+"   目标 "+s.goal.ToString("F2")+" m";
            return $"试装   第 {s.truck} 车   {trials[s.scenario]}   {speed}x\n"+
                $"已放 {s.Count}   候选 {s.boxes.Count}/{s.total}   跳过 {s.skipped} 位\n"+
                phase+(s.reserveNext?"   下位已留空":"")+
                (xr?"\nA 启停   右摇杆留位   扳机换视点\n暂停后 B 重置换场   X 返回":"");
        }
    }
}

using UnityEngine;
using UnityEngine.XR;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalRunner
    {
        DirectLoad direct;
        DirectBook directBook;
        int eye,selectedSeat=-1;
        bool trialRunning,seatLatch,editing;
        float trialUntil;
        string trialNote;
        readonly string[] trials={"标准车厢","占位与挡板","低门封闭","满车混装"};
        void Trial(int scenario)
        {
            if(!running || trialRunning || view.HasSwap || labOpen)return;
            submitted=null;reportNote=null;
            Go(0);paused=true;accumulator=0;selectedSeat=-1;editing=false;trialUntil=0;
            if(directBook==null)directBook=DirectBook.Read();
            direct=view.OpenBay(motion.job.truck,scenario,directBook);
            eye=0;
            if(xr)BayEye();
        }
        void NextTrial()=>Trial((direct.scenario+1)%(offline==null?3:4));
        void BayEye()
        {
            float z=eye==0?-2.22f:eye==1?-.95f:eye==2?direct.depth*.5f-1:direct.depth-2;
            origin.position=PortalView.Bay+new Vector3(eye==0?DirectLoad.X:-.68f,0,z);
        }
        void LeaveTrial()
        {
            trialRunning=false;direct=null;accumulator=0;selectedSeat=-1;editing=false;
            view.CloseBay();Go(0);
        }
        void Feedback(bool ok,string message)
        {
            trialNote=ok?message:"动作或位置不可用";
            trialUntil=Time.unscaledTime+1.5f;Pulse(ok?.2f:.65f);
        }
        void ToggleTrial()
        {
            if(direct.Finished && direct.Count>0 && offline==null && submitted==null)
                StartCoroutine(UploadTrial(direct));
            if(!direct.Finished && !direct.Hold && !direct.manual && !editing && selectedSeat<0)
                trialRunning=!trialRunning;
        }
        void SelectSeat(int dx,int dz)
        {
            if(!direct.AtHome || direct.Finished || direct.lanes*direct.rows==0)return;
            if(selectedSeat<0)selectedSeat=direct.slot;
            trialRunning=false;
            selectedSeat=Mathf.Clamp(selectedSeat/direct.lanes+dz,0,direct.rows-1)*direct.lanes+
                Mathf.Clamp(selectedSeat%direct.lanes+dx,0,direct.lanes-1);
        }
        void ConfirmSeat(bool zone)
        {
            bool ok=zone?direct.Zone(selectedSeat):direct.Select(selectedSeat);
            if(ok)selectedSeat=-1;
            Feedback(ok,zone?"禁放区已更新":"落点已复验");
        }
        void TakeTrial()
        {
            if(!direct.Take()){Feedback(false,"");return;}
            trialRunning=false;accumulator=0;clutch.Release();trialUntil=0;
        }
        void SealOrDrop()
        {
            clutch.Release();
            if(direct.Confirm(xr?"vr":"desktop"))
            {
                trialRunning=!direct.manual;
                Feedback(true,direct.manual?"吸合后请先抬箱":"退出路径已验证");
            }
            else
            {
                trialNote=direct.pose.held?"未到落点或退出受阻":"检查间距和姿态";
                trialUntil=Time.unscaledTime+1.5f;Pulse(.65f);
            }
        }
        void Intervene(int op)
        {
            bool ok=op==0?direct.GateEvent():op==1?direct.Occupy():direct.FailSeal();
            if(direct.Hold)trialRunning=false;
            Feedback(ok,op==0?(direct.gateClosed?"门区已封闭":"门区恢复"):op==1?"已重算箱位":"封带变宽  复验吸盘");
        }
        void Observe()
        {
            eye=(eye+1)%(xr?4:2);
            if(xr)BayEye();
        }
        void HeadsetTrial(InputDevice left,InputDevice right,bool g,bool t,bool a,bool b,bool x,bool reserve,bool stick)
        {
            bool click=t && !wasT;
            if(x && !wasX){LeaveTrial();return;}
            left.TryGetFeatureValue(CommonUsages.gripButton,out bool zone);
            left.TryGetFeatureValue(CommonUsages.triggerButton,out bool events);
            right.TryGetFeatureValue(CommonUsages.primary2DAxis,out var axis);
            if(direct.sealing)return;
            if(direct.manual)
            {
                if(click){SealOrDrop();return;}
                if(a && !wasA){Observe();clutch.Release();return;}
                var p=direct.pose;
                var current=new Pose(p.tip,p.rotation);
                if(!g)clutch.Release();
                var desired=g?clutch.Map(hand,current,p.held?3f:.65f):current;
                if(!p.held && b)desired.rotation=Quaternion.identity;
                if(g || b || Mathf.Abs(axis.x)>.35f)
                    if(!direct.Guide(desired,direct.spacing+axis.x*Time.unscaledDeltaTime*.05f))
                        Feedback(false,"");
                return;
            }
            if(zone && direct.AtHome && !direct.Finished)
            {
                if(selectedSeat<0)SelectSeat(0,0);
                if(axis.magnitude<.35f)seatLatch=false;
                if(!seatLatch && axis.magnitude>.68f)
                {
                    bool horiz=Mathf.Abs(axis.x)>Mathf.Abs(axis.y);
                    SelectSeat(horiz?(int)Mathf.Sign(axis.x):0,horiz?0:-(int)Mathf.Sign(axis.y));
                    seatLatch=true;
                }
                if(click)ConfirmSeat(false);
                else if(b && !wasB)ConfirmSeat(true);
                return;
            }
            selectedSeat=-1;
            if(events)
            {
                if(click)Intervene(1);
                else if(a && !wasA)Intervene(0);
                else if(b && !wasB)Intervene(2);
                return;
            }
            if(stick && !wasStick)TakeTrial();
            else if(a && !wasA)ToggleTrial();
            else if(b && !wasB && !trialRunning)NextTrial();
            else if(click)Observe();
            else if(reserve)direct.ToggleReserve();
        }
        void DesktopTrial()
        {
            if(editing)return;
            bool Key(KeyCode key)=>Input.GetKeyDown(key);
            if(Key(KeyCode.X)){LeaveTrial();return;}
            if(Key(KeyCode.V))Observe();
            if(direct.sealing)return;
            if(direct.manual)
            {
                if(Key(KeyCode.Return)){SealOrDrop();return;}
                float Axis(KeyCode a,KeyCode b)=>(Input.GetKey(a)?1:0)-(Input.GetKey(b)?1:0);
                var p=direct.pose;
                float step=Input.GetKey(KeyCode.LeftShift)?.001f:.016f;
                var d=new Vector3(Axis(KeyCode.D,KeyCode.A),Axis(KeyCode.E,KeyCode.Q),Axis(KeyCode.W,KeyCode.S));
                var rot=Quaternion.Euler(Axis(KeyCode.I,KeyCode.K),Axis(KeyCode.J,KeyCode.L),Axis(KeyCode.U,KeyCode.O));
                var goal=new Pose(p.tip+d*step,Input.GetKey(KeyCode.R)?Quaternion.identity:p.rotation*rot);
                if(!direct.Guide(goal,direct.spacing+Axis(KeyCode.RightBracket,KeyCode.LeftBracket)*.001f))
                    Feedback(false,"");
                return;
            }
            if(Key(KeyCode.C)){if(selectedSeat>=0)selectedSeat=-1;else SelectSeat(0,0);return;}
            if(selectedSeat>=0)
            {
                SelectSeat((Key(KeyCode.RightArrow)?1:0)-(Key(KeyCode.LeftArrow)?1:0),
                    (Key(KeyCode.DownArrow)?1:0)-(Key(KeyCode.UpArrow)?1:0));
                if(Key(KeyCode.Return))ConfirmSeat(false);
                if(Key(KeyCode.Z))ConfirmSeat(true);
                return;
            }
            if(Key(KeyCode.T))TakeTrial();
            if(Key(KeyCode.Space))ToggleTrial();
            if(Key(KeyCode.B) && !trialRunning)NextTrial();
            if(Key(KeyCode.H))direct.ToggleReserve();
            if(Key(KeyCode.G))Intervene(0);
            if(Key(KeyCode.O))Intervene(1);
            if(Key(KeyCode.F))Intervene(2);
        }
        void DrawTrial()
        {
            if(direct.sealing && (!xr || armed))
            {
                accumulator+=Mathf.Min(.1f,Time.unscaledDeltaTime)*30;
                while(accumulator>=1 && direct.sealing){direct.Step();accumulator--;}
            }
            if(trialRunning)
            {
                accumulator+=Mathf.Min(.1f,Time.unscaledDeltaTime)*30*speed;
                while(accumulator>=1 && !direct.Finished && !direct.Hold && !direct.manual)
                {direct.Step();accumulator--;}
                if(direct.Finished || direct.Hold){trialRunning=false;accumulator=0;}
                if(directBook.dirty)directBook.Save();
                if(direct.Finished && direct.Count>0 && offline==null && submitted!=direct)
                    StartCoroutine(UploadTrial(direct));
            }
            view.DrawBay(direct,eye==1,selectedSeat);DockStatus();
        }
        string TrialText()
        {
            var s=direct;
            string info=$"第 {s.truck} 车   {trials[s.scenario]}   {s.Count}/{s.boxes.Count} 箱   分流 {s.deferred.Count}\n";
            if(s.manual)
            {
                var delta=((s.pose.held?s.Drop:s.Pick)-s.pose.tip)*1000;
                return (s.pose.held?"持箱  先提箱再进车":"对位  双盘间距 "+(s.spacing*1000).ToString("F0")+" mm")+
                    $"\n右 {delta.x:F0}   上 {delta.y:F0}   前 {delta.z:F0} mm\n"+
                    (trialUntil>Time.unscaledTime?trialNote:xr?"侧握移动   扳机抓放   A 换视点":"WASD 平移   E Q 升降   回车抓放")+
                    (xr?"\n摇杆调间距   B 调平":"");
            }
            if(selectedSeat>=0)return info+$"第 {selectedSeat/direct.lanes+1} 排   第 {selectedSeat%direct.lanes+1} 列\n"+
                (xr?"摇杆选位  扳机确认  B 禁放或取消":"方向键选位  回车确认  Z 禁放或取消");
            string phase=s.Hold || s.Finished?s.reason:(trialRunning?s.pose.phase:"已暂停")+
                $"   {s.Current.code}   {s.goal:F2} m"+(s.reserveNext?"   已留位":"");
            if(!s.Hold && trialUntil>Time.unscaledTime)phase=trialNote;
            if(s.Finished && reportNote!=null)phase=reportNote;
            return info+$"{s.columns} 列  {s.layers} 层   绕行 {s.detours}   复用 {s.reuses}   横偏 {Mathf.Abs(s.lateral)*1000:F0} mm\n"+phase+
                (xr?"\nA 启停  左摇杆接管  左侧握选位  X 返回\n扳机换视点  暂停后 B 重置换场":"");
        }
    }
}

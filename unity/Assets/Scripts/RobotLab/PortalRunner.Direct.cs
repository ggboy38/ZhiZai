using UnityEngine;
using UnityEngine.XR;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalRunner
    {
        DirectLoad direct;
        DirectBook directBook;
        int eye,selectedSeat=-1;
        float seatHeight,seatDistance,nextPulse;
        bool fine;
        void Calibrate(InputDevice left)
        {
            if(trialRunning || !left.TryGetFeatureValue(CommonUsages.primary2DAxis,out var axis))return;
            if(axis.sqrMagnitude<.3f)return;
            float delta=Mathf.Min(Time.unscaledDeltaTime,.05f)*.45f;
            seatHeight=Mathf.Clamp(seatHeight+axis.y*delta,-.44f,.44f);
            seatDistance=Mathf.Clamp(seatDistance+axis.x*delta,-.38f,.38f);
            BayEye();
        }
        bool trialRunning,seatLatch,editing;
        float trialUntil;
        string trialNote;
        readonly string[] trials={"标准车厢","占位与挡板","低门封闭","满车混装","三箱实操"};
        void Trial(int scenario)
        {
            if(!running || trialRunning || view.HasSwap || labOpen || (direct!=null && submitted==direct && reportNote!="直装结果已复核"))return;
            submitted=null;reportNote=null;seatLatch=fine=false;
            Go(0);paused=true;accumulator=0;selectedSeat=-1;editing=false;trialUntil=0;
            if(scenario!=4 && directBook==null)directBook=DirectBook.Read();
            direct=view.OpenBay(motion.job.truck,scenario,directBook);
            eye=0;
            if(xr)BayEye();
        }
        void NextTrial()=>Trial((direct.scenario+1)%(offline==null?3:4));
        void BayEye()
        {
            float z=eye==0?-2.22f:eye==1?-.95f:eye==2?direct.depth*.5f-1:direct.depth-2;
            origin.position=PortalView.Bay+new Vector3(eye==0?DirectLoad.X+.39f:-.68f,origin.position.y,z+seatDistance);
        }
        void LeaveTrial()
        {
            if(submitted==direct && reportNote!=null && reportNote!="直装结果已复核"){Feedback(false,"");return;}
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
            if(direct.Awaiting && !direct.Approve())
            {
                Feedback(true,direct.Count==0?"请手动接管并完成示教":direct.review??direct.reason??"请手动接管");
                return;
            }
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
            if(direct.lesson!=null && !direct.Awaiting)return;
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
                trialNote=direct.denied;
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
            if(!zone && !events && !direct.manual && !g && !stick)Calibrate(left);
            if(direct.manual)
            {
                if(reserve && !g){fine=!fine;clutch.Release();Pulse(.2f);}
                if(zone && !g && !seatLatch && direct.lesson!=null)
                {
                    direct.lesson.current.hints++;seatLatch=true;
                    Feedback(true,direct.pose.held?"先提箱  横移  前送  再下放":"B 调平  摇杆调间距");
                }
                if(!zone)seatLatch=false;
                if(click){SealOrDrop();return;}
                if(a && !wasA){Observe();clutch.Release();return;}
                bool ready=direct.Ready;
                if(!direct.Hand(clutch,hand,g,b,fine,axis.x,Time.unscaledDeltaTime))
                {
                    if(Time.unscaledTime>=nextPulse)
                    {
                        nextPulse=Time.unscaledTime+.45f;
                        trialNote=direct.denied;trialUntil=Time.unscaledTime+.55f;Pulse(.52f);
                    }
                }
                else if(!ready && direct.Ready){trialUntil=0;Pulse(.23f);}
                return;
            }
            if(direct.lesson!=null)
            {
                if(a && !wasA)ToggleTrial();
                else if(stick && !wasStick && direct.Awaiting)TakeTrial();
                else if(click)Observe();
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
            if(direct.lesson!=null)
            {
                if(Key(KeyCode.T) && direct.Awaiting)TakeTrial();
                if(Key(KeyCode.Space))ToggleTrial();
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
        float sampleTime;
        int sampleFrames;
        void DrawTrial()
        {
            if(xr && armed)
            {
                sampleFrames++;
                sampleTime+=Time.unscaledDeltaTime;
                if(sampleTime>=10f)
                {
                    Debug.Log($"VR_SAMPLE fps={sampleFrames/sampleTime:F1} allocatedMiB={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()/1048576} boxes={direct.Count}");
                    sampleFrames=0;sampleTime=0;
                }
            }
            if(direct.sealing && (!xr || armed))
            {
                accumulator+=Mathf.Min(.1f,Time.unscaledDeltaTime)*30;
                while(accumulator>=1 && direct.sealing){direct.Step();accumulator--;}
            }
            if(trialRunning)
            {
                accumulator+=Mathf.Min(.1f,Time.unscaledDeltaTime)*30*speed;
                int before=direct.Count;
                while(accumulator>=1 && !direct.Finished && !direct.Hold && !direct.manual && !direct.Awaiting)
                {direct.Step();accumulator--;}
                if(direct.lesson!=null && before!=direct.Count)
                {
                    direct.lesson.Save();
                    Debug.Log("VR_LESSON "+JsonUtility.ToJson(direct.lesson.results[before]));
                    trialUntil=0;Pulse(.35f);
                }
                if(direct.Finished || direct.Hold || direct.Awaiting){trialRunning=false;accumulator=0;}
                if(direct.lesson==null && directBook.dirty)directBook.Save();
                if(direct.Finished && direct.Count>0 && offline==null && submitted!=direct)
                    StartCoroutine(UploadTrial(direct));
            }
            view.DrawBay(direct,eye==1,selectedSeat);DockStatus();
        }
        string TrialText()
        {
            var s=direct;
            string info=$"第 {s.truck} 车   {trials[s.scenario]}   {s.Count}/{s.boxes.Count} 箱   分流 {s.deferred.Count}\n";
            if(s.lesson!=null)
            {
                if(s.Finished)return $"实操完成  {s.Count} 箱  复用 {s.reuses} 箱\n记录已保存  不计整托验收\nX 返回";
                info=$"实操 {s.Count+1}/3   {s.Current.code}   {s.Current.grams} g\n";
                if(s.Awaiting)
                {
                    var status=s.Count==0?"首箱必须手动搬运":s.review??s.reason;
                    var input=s.reused?(xr?"A 放行   左摇杆重教":"空格放行   T 重教"):(xr?"按左摇杆接管":"T 接管");
                    return info+(trialUntil>Time.unscaledTime?trialNote:status)+"\n"+input+
                        (xr && s.reused?"\n黄 原轨迹   青 复验轨迹":"");
                }
            }
            if(s.manual)
            {
                var delta=((s.pose.held?s.Drop:s.Pick)-s.pose.tip)*1000;
                if(s.sealing)return "吸合中  请保持";
                if(s.Ready)return (s.pose.held?"已到落区":"双盘已对准")+(xr?"  扣右扳机确认":"  回车确认");
                return (s.pose.held?"持箱  先提箱再进车":"对位  双盘间距 "+(s.spacing*1000).ToString("F0")+" mm")+
                    $"\n右 {delta.x:F0}   上 {delta.y:F0}   前 {delta.z:F0} mm\n"+
                    (trialUntil>Time.unscaledTime?trialNote:xr?"侧握移动   扳机抓放   A 换视点":"WASD 平移   E Q 升降   回车抓放")+
                    (xr?"\n"+(fine?"精细":"标准")+"  按右摇杆切换   B 调平":"");
            }
            if(selectedSeat>=0)return info+$"第 {selectedSeat/direct.lanes+1} 排   第 {selectedSeat%direct.lanes+1} 列\n"+
                (xr?"摇杆选位  扳机确认  B 禁放或取消":"方向键选位  回车确认  Z 禁放或取消");
            string phase=s.Hold || s.Finished?s.reason:(trialRunning?s.pose.phase:"已暂停")+
                $"   {s.Current.code}   {s.goal:F2} m"+(s.reserveNext?"   已留位":"");
            if(!s.Hold && trialUntil>Time.unscaledTime)phase=trialNote;
            if(s.Finished && reportNote!=null)phase=reportNote;
            return info+$"{s.columns} 列  {s.layers} 层   绕行 {s.detours}   复用 {s.reuses}   横偏 {Mathf.Abs(s.lateral)*1000:F0} mm\n"+phase+
                (xr?"\nA 启停  左摇杆接管  左侧握选位  X 返回\n扳机换视点  左摇杆调高低远近  B 换场":"");
        }
    }
}

using UnityEngine;
using UnityEngine.XR;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalRunner
    {
        Font chinese;
        TextMesh board,wrist;
        Material whitePanel;
        Transform destination;
        bool gateNext,routeDrag,menuOpen,stickHeld,twoHands,aiming;
        bool reviewGrip,reviewMenuRelease;
        int choice;
        CartonCase sample;
        readonly string[] cases={"普通","进站偏移","偏重箱","宽封带","易损箱"};
        float routeHeight,routeSide,firstHeight,firstSide,firstSpan,firstAngle,startYaw,startScale;
        Vector3 dragStart;
        string routeReason;
        readonly string[] commands={"供料工位","龙门码垛","整车总览","配载沙盘","车厢复核","新箱复核","挡板演练","预约示教","箱型","ROBOT LAB","车厢直装试验","三箱实操","调度中心","异常接管"};
        readonly string[] stages={"待示教","接近箱面","双盘吸合","提箱","沿轨搬运","下放","释放","退让","回程","交接完成"};

        TextMesh Sign(string name,Transform parent,float size,float width,float height,bool dark)
        {
            var face=new GameObject(name,typeof(TextMesh)).GetComponent<TextMesh>();
            face.transform.SetParent(parent,false);
            face.anchor=TextAnchor.MiddleCenter;face.alignment=TextAlignment.Center;
            face.font=chinese;face.fontSize=52;face.characterSize=size;
            face.GetComponent<MeshRenderer>().sharedMaterial=chinese.material;
            face.color=dark?Color.white:new Color(.05f,.14f,.28f);
            var plate=GameObject.CreatePrimitive(PrimitiveType.Cube);
            plate.GetComponent<Collider>().enabled=false;
            plate.transform.SetParent(face.transform,false);
            plate.transform.localScale=new Vector3(width,height,.008f);
            plate.transform.localPosition=Vector3.forward*.012f;
            if(dark)plate.GetComponent<Renderer>().material.color=new Color(.03f,.10f,.21f);
            else plate.GetComponent<Renderer>().sharedMaterial=whitePanel;
            return face;
        }
        void SetupConsole()
        {
            chinese=Resources.Load<Font>("DepotCN");
            if(!chinese)throw new System.InvalidOperationException("MISSING DEPOT FONT");
            whitePanel=new Material(Resources.Load<Material>("Pointer")){color=new Color(.96f,.985f,1)};
            board=Sign("Live dispatch",transform,.024f,3.86f,1.04f,true);
            board.transform.position=new Vector3(1.61f,3.55f,3.15f);
            if(!xr)return;
            wrist=Sign("Wrist",transform,.0056f,.44f,.43f,false);
            wrist.gameObject.SetActive(false);
            destination=GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
            destination.GetComponent<Collider>().enabled=false;
            destination.SetParent(transform,false);
            destination.localScale=new Vector3(.3f,.005f,.3f);
            destination.gameObject.SetActive(false);
        }
        void OnDestroy()
        {
            if(whitePanel)Destroy(whitePanel);
        }
        void UpdateBoard()
        {
            var v=motion.job;
            string state=complete?"整单完成":cycle.RouteHold?"等待接管":paused?"已暂停":"运行中";
            string message=$"<color=#72C7FF>智载空间     /     物流装载中心</color>     {state}\n"+
                $"第 {v.truck} 车     托盘 {v.pallet}     第 {v.stop} 站\n"+
                $"已验收 {verified} / {total} 箱      本托 {motion.index} / {v.items.Length} 箱\n"+
                $"地轨 {railCount+(complete?0:cycle.transfers)} 箱     模板复用 {reusedCount+(complete?0:cycle.reuses)} 次";
            if(board.text!=message)board.text=message;
        }
        readonly string[] lanes={"标准供料","升降挡板","狭窄侧通道","通道封闭"};
        void RequestLab()
        {
            if(!running || complete || cycle.Carrying || cycle.Preview || cycle.RouteHold)return;
            Go(0);
            gateNext=cycle.gateQueued=false;
            queueTeach=cycle.waiting=false;
            sample=cycle.nextCase=CartonCase.Normal;
            labQueued=true;
            if(cycle.CanInspect)EnterLab();
        }
        void EnterLab()
        {
            Go(0);
            paused=true;accumulator=0;labQueued=false;labOpen=true;
            cycle.SetLane(lane);
            var box=motion.job.items[motion.index];
            labPlan=LabRoute.Find(box,library,lane);
            view.ShowLab(box,lane,labPlan);
            Debug.Log($"DOCK_LAB {motion.job.pallet} {box.code} lane={lane} reachable={labPlan!=null}");
        }
        void LeaveLab()
        {
            labOpen=false;view.HideLab();clutch.Release();confirm=grip=false;
        }
        void ChangeLane()
        {
            if(offline==null)return;
            lane=(lane+1)%lanes.Length;
            EnterLab();
        }
        void DispatchLab(bool teach)
        {
            if(lane==3 || (!teach && labPlan==null)){Pulse(.7f);return;}
            LeaveLab();
            if(teach)Teach();
            else {paused=false;cycle.approved=labPlan;}
        }
        string LabText()
        {
            var a=motion.job.items[motion.index];
            string decision=lane==3?"禁止派发   通道封闭":labPlan==null?"无自动路线   等待示教":
                !labPlan.generated?"可复用   "+labPlan.carton:
                $"可达   提升 {Mathf.Max(labPlan.lift,labPlan.crossHeight)*1000:F0}   侧移 {labPlan.side*1000:F0} mm";
            return $"{motion.job.pallet}   {a.code}    {lanes[lane]}\n"+
                $"{a.FeedLength} × {a.FeedWidth} × {a.height} mm    {a.grams/1000f:F2} kg\n"+decision+
                (xr?"\nA 执行   B 示教   "+(offline!=null?"X 换通道":"订单锁定")+"   扳机返回":"");
        }
        string PanelText()
        {
            string bottom=$"{verified}/{total} 箱    {speed}x    X 换位    Y 返回";
            if(fault!=null)return "作业停止\n"+fault+"\nY 返回";
            if(blockedBy!=null)
            {
                string reason=blockedBy=="RELEASE RIGHT BUTTONS"?"请松开右手侧握、扳机和按键":
                    blockedBy=="HEAD TRACKING LOST"?"头显跟踪中断":blockedBy=="APP PAUSED"?"程序失去焦点":"右手跟踪中断    请唤醒手柄";
                return reason+"\n恢复后按 A 继续";
            }
            if(direct!=null)return TrialText();
            if(labOpen)return LabText();
            if(status=="CONNECTION LOST")return "回执中断\n恢复连接后按 A 重试";
            if(station==2 && paused && motion!=null && !complete)
                return $"调度中心    第 {motion.job.truck} 车    {motion.job.pallet}\n已验收 {verified}/{total} 箱    本托 {motion.job.items.Length} 箱\n左扳机 选择工位    A 继续作业";
            if(station>=3)
            {
                if(view.HasSwap)return SwapInfo();
                if(station==3 && view.CanGrabPallet)
                    return view.PalletReviewInfo()+(view.HoldingPallet?"":"\n"+(revisionNote??"按右摇杆推荐   A 换站   B 换车   X 返回"));
                return view.AuditInfo()+(station==3?
                    "\n发车页可换托   A 换站   右扳机 分合":"\nA 换站    B 换车    X 返回");
            }
            if(complete)return $"整单完成    {verified} 箱\n地轨 {railCount} 箱    复用 {reusedCount} 次\nY 返回";
            if(menuOpen)return "腕部菜单\n左摇杆选择   右扳机确认";
            if(paused && labQueued)return "ROBOT LAB    等待下一只六轴箱\nA 继续作业    到位自动暂停";
            if(paused && cycle!=null && cycle.Carrying)return "持箱暂停    A 继续\n松开侧握不会掉箱";
            if(paused)return "已暂停    A 自动    B 搬运示教\n"+
                (gateNext?"已预约挡板演练":sample!=CartonCase.Normal?"下一箱    "+cases[(int)sample]:"按右摇杆    新箱复核 "+(review?"开":"关"))+
                "\n左扳机 菜单    X 换位    Y 返回";
            if(cycle!=null && cycle.Carrying)
            {
                if(station!=0)return "持箱等待    按 X 返回供料工位";
                var f=cycle.feed;
                var p=f.CarryPoint;
                float left=RailFeed.Travel-p.z;
                string action=f.AtLanding?(xr?"松开侧握    扣右扳机放箱":"回车放箱"):
                    carryError=="RETURN BLOCKED"?"回程受阻    调整落点":
                    carryError=="CARTON / FIXTURE" && f.sidePost && p.y>=.13f?"侧柱阻挡    向右移动":
                    carryError=="CARTON / FIXTURE" || carryError=="LIFT FIRST"?"遇阻    先向上提箱":
                    left>.055f?p.y<(cycle.GateRaised?.14f:.065f)?"先抬高箱子":
                    f.sidePost && p.z<.89f && p.x<.045f?"向右偏移约 50 mm 后前送":"向前送至绿色交接区":
                    Mathf.Abs(p.x)>.03f?p.x>0?"向左微调":"向右微调":"缓慢下放到台面";
                return $"已吸合    抬高 {p.y*1000:F0} mm    剩余 {left*1000:F0} mm\n{action}\n"+
                    (xr?"按住右侧握搬运    松开悬停":"E 提升   Q 下放   W 前进   S 后退");
            }
            if(cycle!=null && cycle.RouteHold)
            {
                if(station!=0)return "搬运受阻    已持箱\n按 X 返回供料工位接管";
                string verdict=routeReason==null?"路径通过    扣扳机继续":
                    routeReason=="CARTON / FIXTURE"?"挡板过高    抬高手柄":"路径受阻    调整高度或横移";
                return $"接管    提升 {routeHeight*1000:F0}    横移 {routeSide*1000:F0} mm\n{verdict}\n侧握调路径    B 重置";
            }
            if(cycle!=null && cycle.Preview)
            {
                var f=cycle.feed;
                if(station!=0)return "等待人工示教\n按 X 返回供料工位";
                string prompt=confirm?"正在验证路径":!aligned?"自动对位":hint=="TRIGGER TO TEST"?"扣右扳机试抓":
                    hint=="B TO RECENTER"?"偏移过大    B 回正":hint.Contains("RESET")?"抓取受限    B 回正":"侧握微调";
                if(aligned && !confirm)
                {
                    if(f.part.training==CartonCase.Weighted && !f.AssistedTarget(out _,out _))prompt="侧握向右微调至绿点";
                    if(f.part.training==CartonCase.WideTape && !f.AssistedTarget(out _,out _))prompt="向右推摇杆增大间距";
                    if(f.part.training==CartonCase.Offset && Mathf.Abs(f.tcp.position.x-f.Pick.x)>.015f)prompt="右移到箱面标记";
                }
                return $"{cases[(int)f.part.training]}   {f.part.code}   {f.part.grams/1000f:F1} kg\n{prompt}    B 回正\n双盘间距 {f.spacing*1000:F0} mm    右摇杆调整";
            }
            string state=cycle!=null && cycle.Active?"六轴    "+stages[(int)cycle.feed.stage]:
                motion==null?"等待任务":motion.phase=="LOAD TRUCK"?"整托入车":motion.held?"龙门搬运":"龙门码垛";
            string mode=labQueued?"等待下一只六轴箱":gateNext?"挡板演练已预约":queueTeach?"等待示教":review?"新箱复核已开启":"A 暂停    左扳机 菜单";
            return state+"\n"+mode+"\n"+bottom;
        }

        void Pulse(float intensity)
        {
            if(!xr)return;
            var d=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if(d.TryGetHapticCapabilities(out var c) && c.supportsImpulse)d.SendHapticImpulse(0,intensity,.09f);
        }
        void ResetConsole()
        {
            menuOpen=routeDrag=twoHands=aiming=false;
            view?.CancelPallet();
            if(wrist)wrist.gameObject.SetActive(false);
            if(destination)destination.gameObject.SetActive(false);
        }
        void Go(int next)
        {
            confirm=false;clutch.Release();grip=false;ResetConsole();
            station=next;
            if(next>=3){paused=true;accumulator=0;}
            view.Review(next>=3?next:0);
            if(xr)PositionStage();
            else if(next<3)view.Frame(next==0?3:next==1?0:2);
            Pulse(.18f);
        }
        void Command(int code)
        {
            if(code==11){if(offline=="DockPractice")Trial(4);else Notice("请进入离线练习");return;}
            if(code==12){paused=true;Go(2);return;}
            if(code==13){Trial(1);return;}
            if(code==10){Trial(0);return;}
            if(code==9){if(labQueued)labQueued=false;else RequestLab();return;}
            if(code<5){Go(code);return;}
            if(code==5)ToggleReview();
            if(code==6 && lane==0 && offline!=null && !cycle.Carrying && !cycle.RouteHold && !complete)
                gateNext=cycle.gateQueued=!gateNext;
            if(code==7 && station<3)Teach();
            if(code==8 && offline!=null && !complete)
                cycle.nextCase=sample=(CartonCase)(((int)sample+1)%cases.Length);
        }
        void Route(float height,float side,bool test)
        {
            float h=Mathf.Clamp(height,cycle.feed.clearance,.195f);
            float x=Mathf.Clamp(side,-.06f,.06f);
            if(Mathf.Abs(h-routeHeight)>.0009f || Mathf.Abs(x-routeSide)>.0009f)
            {
                routeHeight=h;routeSide=x;
                routeReason=cycle.feed.ValidateRoute(h,x);
            }
            if(!test)return;
            routeReason=cycle.ResumeRoute(routeHeight,routeSide,xr?"vr":"desktop");
            Pulse(routeReason==null ? .3f : .7f);
            if(routeReason==null)
            {
                routeDrag=false;grip=false;clutch.Release();
                Debug.Log($"DOCK_REROUTE h={routeHeight} side={routeSide}");
            }
        }
        bool DesktopConsole()
        {
            if(labOpen)
            {
                if(Input.GetKeyDown(KeyCode.X))ChangeLane();
                if(Input.GetKeyDown(KeyCode.Return))DispatchLab(false);
                else if(Input.GetKeyDown(KeyCode.T))DispatchLab(true);
                return true;
            }
            if(view.HasSwap)
            {
                if(Input.GetKeyDown(KeyCode.Return))Decide(true);
                if(Input.GetKeyDown(KeyCode.Backspace))Decide(false);
                return true;
            }
            if(direct!=null)
            {
                DesktopTrial();
                return true;
            }
            if(offline=="DockPractice" && Input.GetKeyDown(KeyCode.U)){Trial(4);return true;}
            if(Input.GetKeyDown(KeyCode.J)){Trial(0);return true;}
            if(Input.GetKeyDown(KeyCode.L)){RequestLab();return true;}
            if(Input.GetKeyDown(KeyCode.M))Go(station==3?0:3);
            if(Input.GetKeyDown(KeyCode.I))Go(station==4?0:4);
            if(station>=3)
            {
                if(Input.GetKeyDown(KeyCode.H))Suggest();
                if(Input.GetKeyDown(KeyCode.N))view.Review(station,0,1);
                if(Input.GetKeyDown(KeyCode.V))view.Review(station,1);
                if(Input.GetKeyDown(KeyCode.F))view.Review(station,0,0,true);
                if(Input.GetMouseButton(1))view.heading+=Input.GetAxis("Mouse X")*3;
                view.scale=Mathf.Clamp(view.scale+Input.mouseScrollDelta.y*.09f,.5f,1.45f);
                return true;
            }
            if(Input.GetKeyDown(KeyCode.G))Command(6);
            if(Input.GetKeyDown(KeyCode.K))Command(8);
            if(!cycle.RouteHold || paused)return false;
            float delta=Time.unscaledDeltaTime*.05f;
            Route(routeHeight+Input.GetAxisRaw("Vertical")*delta,routeSide+Input.GetAxisRaw("Horizontal")*delta,
                Input.GetKeyDown(KeyCode.Return));
            return true;
        }
        bool ConsoleInput(InputDevice left,InputDevice right,bool g,bool t,bool a,bool b,bool x,bool suggest)
        {
            if(cycle==null || view==null)return false;
            if(direct!=null)
            {
                if(reviewMenuRelease)
                {
                    if(left.TryGetFeatureValue(CommonUsages.triggerButton,out bool down) && down)return true;
                    reviewMenuRelease=false;
                }
                left.TryGetFeatureValue(CommonUsages.primary2DAxisClick,out bool teachKey);
                HeadsetTrial(left,right,g,t,a,b,x,suggest,teachKey);
                return true;
            }
            if(labOpen)
            {
                if(x && !wasX)ChangeLane();
                else if(a && !wasA)DispatchLab(false);
                else if(b && !wasB)DispatchLab(true);
                else if(t && !wasT)LeaveLab();
                return true;
            }
            if(view.HasSwap)
            {
                if(a && !wasA)Decide(true);
                else if(b && !wasB)Decide(false);
                return true;
            }
            bool valid=PoseOf(left,out var palm);
            left.TryGetFeatureValue(CommonUsages.triggerButton,out bool show);
            left.TryGetFeatureValue(CommonUsages.primary2DAxis,out var stick);
            left.TryGetFeatureValue(CommonUsages.gripButton,out bool grab);
            if(!show)reviewMenuRelease=false;
            if(valid && show && !reviewMenuRelease && !g && !routeDrag)
            {
                if(!menuOpen)
                {
                    view.CancelPallet();
                    clutch.Release();grip=confirm=routeDrag=twoHands=false;
                    paused=true;accumulator=0;
                    aiming=false;destination.gameObject.SetActive(false);
                }
                menuOpen=true;wrist.gameObject.SetActive(true);
                var pos=origin.TransformPoint(palm.position)+Vector3.up*.205f;
                wrist.transform.SetPositionAndRotation(pos,Quaternion.LookRotation(pos-view.Camera.transform.position));
                if(Mathf.Abs(stick.y)<.3f)stickHeld=false;
                if(!stickHeld && Mathf.Abs(stick.y)>.68f)
                {
                    choice=(choice+(stick.y>0?commands.Length-1:1))%commands.Length;stickHeld=true;Pulse(.1f);
                }
                int first=choice/7*7;
                string body=$"<color=#1863C7>工位 {first/7+1}/2   {motion.job.pallet}   {verified}/{total} 箱</color>";
                for(int i=first;i<first+7;i++)
                {
                    string row=commands[i];
                    if(i==11 && offline!="DockPractice")row+="  仅练习";
                    if(i==5)row+=review?"   开":"   关";
                    if(i==6)row+=lane!=0?"   工位锁定":offline==null?"   仅离线":gateNext?"   开":"   关";
                    if(i==9 && labQueued)row+="   取消预约";
                    if(i==8)row+="   "+(offline==null?"仅离线":cases[(int)sample]);
                    body+="\n"+(choice==i?"<color=#165DE0>【 "+row+" 】</color>":row);
                }
                wrist.text=body+"\n摇杆切换   右扳机进入";
                if(t && !wasT)
                {
                    Command(choice);
                    if(choice==3 || choice>=10)reviewMenuRelease=true;
                }
                return true;
            }
            if(menuOpen){ResetConsole();return true;}
            if(station>=3)
            {
                if(suggest && !g && view.CanGrabPallet){Suggest();return true;}
                bool pressGrip=g && !reviewGrip;
                reviewGrip=g;
                grip=g;
                if(x && !wasX){Go(0);return true;}
                if(view.HoldingPallet)
                {
                    if(g)view.DragPallet(origin.TransformPoint(hand.position));
                    else Pulse(view.ReleasePallet()?.35f:.12f);
                    return true;
                }
                if(a && !wasA)view.Review(station,0,1);
                if(b && !wasB)view.Review(station,1);
                if(t && !wasT && !g && station==3)view.Review(3,0,0,true);
                if(valid && grab && g && station==3)
                {
                    view.CancelPallet();
                    var d=hand.position-palm.position;
                    float angle=Mathf.Atan2(d.z,d.x)*Mathf.Rad2Deg;
                    if(!twoHands && d.magnitude>.1f)
                    {
                        firstSpan=d.magnitude;firstAngle=angle;startScale=view.scale;startYaw=view.heading;
                        twoHands=true;
                    }
                    if(twoHands)
                    {
                        view.scale=Mathf.Clamp(startScale*d.magnitude/firstSpan,.5f,1.45f);
                        view.heading=startYaw-Mathf.DeltaAngle(firstAngle,angle);
                    }
                }
                else
                {
                    twoHands=false;
                    view.AimPallet(new Ray(origin.TransformPoint(hand.position),
                        origin.TransformDirection(hand.rotation*Vector3.forward)));
                    if(pressGrip && !grab && view.GrabPallet(origin.TransformPoint(hand.position)))Pulse(.18f);
                }
                return true;
            }
            if(cycle.RouteHold && !paused && station==0)
            {
                if(a && !wasA){paused=true;routeDrag=false;return true;}
                if(x && !wasX){Go(1);return true;}
                if(g && !routeDrag)
                {
                    routeDrag=true;dragStart=hand.position;firstHeight=routeHeight;firstSide=routeSide;
                }
                if(!g)routeDrag=false;
                if(b && !wasB){routeDrag=false;Route(cycle.feed.clearance,0,false);}
                else if(routeDrag)Route(firstHeight+(hand.position.y-dragStart.y)*.45f,
                    firstSide+(hand.position.x-dragStart.x)*.25f,t && !wasT);
                else if(t && !wasT)Route(routeHeight,routeSide,true);
                return true;
            }
            if(station<2 && valid && !g && !t && !cycle.Preview && !cycle.RouteHold && !cycle.Carrying)
            {
                if(stick.y>.7f)
                {
                    var dir=palm.rotation*Vector3.forward;
                    float floor=-origin.position.y;
                    float distance=dir.y<-.12f?(floor-palm.position.y)/dir.y:-1;
                    var goal=origin.TransformPoint(palm.position+dir*distance);
                    aiming=distance>.2f && distance<7f && goal.x>.15f && goal.x<6.1f &&
                        goal.z> -5.6f && goal.z< -1.5f;
                    destination.gameObject.SetActive(aiming);
                    if(aiming)destination.position=new Vector3(goal.x,.01f,goal.z);
                }
                else if(aiming && stick.magnitude<.25f)
                {
                    var head=view.Camera.transform.localPosition;
                    origin.position=new Vector3(destination.position.x-head.x,origin.position.y,destination.position.z-head.z);
                    aiming=false;destination.gameObject.SetActive(false);Pulse(.18f);
                }
            }
            else if(aiming){aiming=false;destination.gameObject.SetActive(false);}
            return false;
        }
        void ChineseGui()
        {
            var prior=GUI.skin.font;
            GUI.skin.font=chinese;
            var text=new GUIStyle(GUI.skin.label){fontSize=16,alignment=TextAnchor.MiddleLeft};
            var title=new GUIStyle(text){fontSize=20,fontStyle=FontStyle.Bold};
            var button=new GUIStyle(GUI.skin.button){fontSize=15};
            GUI.color=new Color(.045f,.11f,.21f,.96f);
            GUI.DrawTexture(new Rect(16,16,338,167),Texture2D.whiteTexture);
            GUI.color=new Color(.31f,.79f,1);
            GUI.Label(new Rect(32,24,310,32),"智载空间     /     "+(direct!=null?"车厢直装":labOpen?"ROBOT LAB":station>=3?"计划复核":"装载调度"),title);
            GUI.color=Color.white;
            string prompt=direct!=null?TrialText():view.HasSwap?SwapInfo():labOpen?LabText():station>=3?view.AuditInfo()+"\nN 换站   V 换车   F 分解   M 沙盘":
                cycle.RouteHold?$"搬运受阻   提升 {routeHeight*1000:F0} mm\n方向键调路径    回车复验\n"+(routeReason==null?"路径可用":"请提高越障点或减小横移"):
                cycle.Preview || cycle.Carrying || (paused && labQueued)?PanelText():
                $"验收 {verified}/{total} 箱    {speed}x    "+(paused?"已暂停":complete?"完成":"运行中")+
                $"\n{status}\n地轨 {railCount+(complete?0:cycle.transfers)} 箱    复用 {reusedCount+(complete?0:cycle.reuses)} 次";
            GUI.Label(new Rect(32,61,312,82),fault??prompt,text);
            GUI.Label(new Rect(32,140,308,34),direct!=null?(direct.lesson!=null?"三箱实操   T 接管   空格放行":direct.manual?"R 调平   [ ] 间距   Shift 微调":"G 开关门   O 占位   F 封带   试装"):labOpen?"回车执行   T 示教   Esc 返回":station>=3?(revisionNote??"H 推荐换位   右键旋转   滚轮缩放"):cycle.Carrying?"A / D 横移    到位后回车放箱":cycle.Preview?"WASD 移动   [ ] 间距   回车试抓":"T 预约示教     G 挡板演练    R 复核",text);
            if(editing)DrawManifest(text,button);
            GUILayout.BeginArea(new Rect(16,Screen.height-62,Screen.width-32,50));
            GUILayout.BeginHorizontal();
            bool Press(string caption)=>GUILayout.Button(caption,button,GUILayout.Height(41));
            if(direct!=null)
            {
                if(!editing && selectedSeat<0 && !direct.manual)
                {
                    if(!direct.Finished && !direct.Hold && Press(trialRunning?"暂停":direct.Awaiting?"复验放行":"开始"))ToggleTrial();
                    if(!direct.Finished && Press("接管 T"))TakeTrial();
                    if(direct.lesson==null && direct.CanReserve && Press(direct.reserveNext?"取消留位 H":"留位 H"))direct.ToggleReserve();
                    if(direct.lesson==null && !trialRunning && Press("重置换场 B"))NextTrial();
                    if(direct.lesson==null && direct.AtHome && !direct.Finished && Press("选位 C"))SelectSeat(0,0);
                    if(direct.lesson==null && direct.AtHome && !direct.Finished && Press("改箱"))Manifest(false);
                    if(direct.lesson==null && Press("插单"))Manifest(true);
                    if(Press(speed+"x"))speed=speed==1?4:speed==4?12:speed==12?32:1;
                }
                if(direct.manual && Press(direct.pose.held?"确认放置":"确认吸合"))SealOrDrop();
                if(Press(eye==0?"全车 V":"近景 V"))Observe();
                if(Press("返回工位 X"))LeaveTrial();
            }
            else if(view.HasSwap)
            {
                if(Press(uncertain?"重试":"应用换位"))Decide(true);
                if(!uncertain && Press("撤销"))Decide(false);
            }
            else if(labOpen)
            {
                if(offline!=null && Press("切换通道 X"))ChangeLane();
                if(labPlan!=null && Press("采用路线"))DispatchLab(false);
                if(lane!=3 && Press("手动示教"))DispatchLab(true);
                if(Press("返回工位"))LeaveLab();
            }
            else if(station>=3)
            {
                if(view.CanGrabPallet && Press("推荐换位 H"))Suggest();
                if(Press("下一车"))view.Review(station,1);
                if(Press("下一站"))view.Review(station,0,1);
                if(station==3 && Press("拆分托盘"))view.Review(3,0,0,true);
                if(Press(station==3?"进入车厢":"配载沙盘"))Go(station==3?4:3);
                if(Press("返回工位"))Go(0);
            }
            else
            {
                if(Press(paused?"继续":"暂停"))paused=!paused;
                if(Press("视角"))view.Next();
                if(Press("配载沙盘"))Go(3);
                if(running && offline=="DockPractice" && Press("三箱实操 U"))Trial(4);
                if(running && Press("车厢直装 J"))Trial(0);
                if(Press(labQueued?"取消预约":"ROBOT LAB")){if(labQueued)labQueued=false;else RequestLab();}
                if(Press("预约示教"))Teach();
                if(Press(review?"复核开":"复核关"))ToggleReview();
                if(offline!=null && Press(cases[(int)sample]+" K"))Command(8);
                if(lane==0 && offline!=null && Press(gateNext?"取消挡板":"挡板演练"))Command(6);
                if(Press("速度 "+speed+"x"))speed=speed==1?4:speed==4?12:speed==12?32:1;
                if(status=="CONNECTION LOST" && Press("重试"))retry=true;
            }
            if(Press("退出"))CloseDock();
            GUILayout.EndHorizontal();GUILayout.EndArea();GUI.skin.font=prior;
        }
    }
}

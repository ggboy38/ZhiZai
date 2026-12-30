using UnityEngine;
using System.Collections.Generic;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalView
    {
        public static readonly Vector3 Bay=new Vector3(0,0,62);
        Transform bay,targetSlot,reservation,basePlate,mast,barrier,marker,tipGuide;
        int intrusions;
        LineRenderer taughtPath,replayPath;
        int previewIndex=-1;
        Transform readyDot;
        LineRenderer LessonLine(string name,Color c)
        {
            var line=Group(bay,name,Vector3.zero).gameObject.AddComponent<LineRenderer>();
            line.sharedMaterial=Resources.Load<Material>("Pointer");
            line.startColor=line.endColor=c;
            line.startWidth=line.endWidth=.014f;
            line.useWorldSpace=false;line.positionCount=0;
            return line;
        }
        readonly List<Transform> marks=new List<Transform>();
        DockModel directArm;
        readonly List<Transform> loose=new List<Transform>();


        public void CloseBay()
        {
            if(!bay)return;
            bay.gameObject.SetActive(false);
            if(Application.isPlaying)Object.Destroy(bay.gameObject);
            else Object.DestroyImmediate(bay.gameObject);
            loose.Clear();marks.Clear();intrusions=0;
        }
        public DirectLoad OpenBay(int truck,int scenario,DirectBook book=null)
        {
            CloseBay();
            var sim=scenario==4?DirectLoad.Practice(order):scenario==3?new DirectLoad(JsonUtility.FromJson<PortalOrder>(
                Resources.Load<TextAsset>("Dock180").text),1,scenario,book):new DirectLoad(order,truck,scenario,book);
            bay=Group(root,"Direct loading",Bay);
            float length=sim.depth;
            IndustrialModel.Workshop(bay,new Vector3(sim.width/2.44f,sim.height/2.45f,length/9.2f));
            Part(bay,"Deck",new Vector3(0,-.05f,length/2),new Vector3(sim.width,.1f,length),Metal);
            Part(bay,"Dock",new Vector3(-.5f,-.065f,-1.12f),new Vector3(4,.13f,2.24f),Blue);
            Part(bay,"Infeed",DirectLoad.Table.center,DirectLoad.Table.size,Blue);
            for(int i=0;i<sim.fixtures.Count;i++)
            {
                if(i==0 || i==4 || (i==1 && !headset))continue; // cutaway wall and ceiling, still checked by solver
                var b=sim.fixtures[i];
                Part(bay,"Fixture "+i,b.center,b.size,i>=7?"B83227":i==1 || i==3 || i==5?Gold:"DDE6EB");
            }
            basePlate=Part(bay,"Mobile base",Vector3.zero,new Vector3(.37f,.13f,.40f),Blue);
            for(int j=-1;j<=1;j+=2)
            {
                Part(basePlate,"Warning",new Vector3(0,.19f,j*.502f),new Vector3(.78f,.18f,.01f),Gold);
                for(int k=-1;k<=1;k+=2)
                {
                    Part(basePlate,"Drive",new Vector3(j*.48f,-.11f,k*.31f),new Vector3(.075f,.69f,.26f),Dark);
                    Part(basePlate,"Hub",new Vector3(j*.522f,-.11f,k*.31f),new Vector3(.016f,.33f,.12f),Metal);
                }
            }
            mast=Part(bay,"Lift",Vector3.zero,Vector3.one,Metal);
            barrier=Part(bay,"Gate",sim.Gate.center,sim.Gate.size,"BD372A");
            for(int i=0;i<sim.lanes*sim.rows;i++)
            {
                var p=sim.Floor(i);
                Part(bay,"Pitch",p+new Vector3(0,.001f,-.29f),new Vector3(.54f,.002f,.012f),Blue);
                if(i%sim.lanes==0)Part(bay,"Rib",new Vector3(sim.width/2-.01f,sim.height/2,p.z),new Vector3(.02f,sim.height,.024f),Metal);
            }
            targetSlot=Part(bay,"Target",Vector3.zero,new Vector3(.55f,.003f,.48f),Mint);
            reservation=Part(bay,"Next",Vector3.zero,targetSlot.localScale,Gold);
            marker=Part(bay,"Selection",Vector3.zero,new Vector3(.54f,.012f,.53f),"1263EB");
            tipGuide=Part(bay,"Grip target",Vector3.zero,new Vector3(.032f,.003f,.032f),Mint,true);
            readyDot=Part(bay,"Aligned",Vector3.zero,new Vector3(.066f,.006f,.066f),"25FCA4",true);
            previewIndex=-1;
            if(sim.lesson!=null)
            {
                taughtPath=LessonLine("Taught",new Color(1,.57f,.04f));
                replayPath=LessonLine("Revalidated",new Color(.04f,.95f,.91f));
            }
            directArm=new DockModel(bay);
            DrawBay(sim);
            return sim;
        }
        public void DrawBay(DirectLoad sim,bool wide=false,int selected=-1)
        {
            var p=sim.pose;
            barrier.gameObject.SetActive(sim.gateClosed);
            while(intrusions<sim.intrusions.Count)
            {
                var b=sim.intrusions[intrusions++];
                Part(bay,"Intrusion",b.center,b.size,"C12A30");
            }
            marker.gameObject.SetActive(selected>=0);
            if(selected>=0)
            {
                var location=sim.Floor(selected);
                foreach(var b in sim.placed)
                    if(Mathf.Abs(b.center.x-location.x)<.01f && Mathf.Abs(b.center.z-location.z)<.01f)
                        location.y=Mathf.Max(location.y,b.max.y);
                marker.localPosition=location+Vector3.up*.008f;
            }
            if(sim.lesson!=null)
            {
                bool show=sim.Awaiting && sim.reused;
                taughtPath.enabled=replayPath.enabled=show;
                if(show && previewIndex!=sim.Count)
                {
                    previewIndex=sim.Count;
                    var raw=sim.Trace(true);var adjusted=sim.Trace(false);
                    taughtPath.positionCount=raw.Length;taughtPath.SetPositions(raw);
                    replayPath.positionCount=adjusted.Length;replayPath.SetPositions(adjusted);
                }
            }
            readyDot.gameObject.SetActive(sim.Ready);
            if(sim.Ready)readyDot.localPosition=(p.held?sim.Drop:sim.Pick)+Vector3.up*.007f;
            tipGuide.gameObject.SetActive(sim.manual && !p.held);
            if(sim.manual && !p.held)tipGuide.localPosition=sim.Pick+Vector3.up*.002f;
            targetSlot.gameObject.SetActive(!sim.Finished);
            targetSlot.localPosition=sim.target+Vector3.up*.002f;
            if(!sim.Finished)targetSlot.localScale=new Vector3(sim.Current.FeedWidth*.001f,.003f,sim.Current.FeedLength*.001f);
            reservation.gameObject.SetActive(sim.reserveNext);
            if(sim.reserveNext)reservation.localPosition=sim.Floor(sim.Pending)+Vector3.up*.002f;
            while(marks.Count<sim.reserved.Count)
                marks.Add(Part(bay,"Reserved",Vector3.zero,reservation.localScale,Gold));
            for(int i=0;i<marks.Count;i++)
            {
                marks[i].gameObject.SetActive(i<sim.reserved.Count);
                if(i<sim.reserved.Count)marks[i].localPosition=sim.Floor(sim.reserved[i])+Vector3.up*.002f;
            }
            if(p.joints==null)
            {
                if(!sim.Finished)throw new System.InvalidOperationException("DIRECT POSE");
                p.pivot=new Vector3(DirectLoad.X,.35f,DirectLoad.Feed-.57f);
                if(Arm.Solve(new Pose(new Vector3(0,.516f,.57f),Quaternion.identity),out p.joints)!=null)
                    throw new System.InvalidOperationException("DIRECT PARK");
            }
            directArm.Draw(p.pivot,p.joints,sim.spacing,Quaternion.identity);
            basePlate.localPosition=new Vector3(p.pivot.x,.065f,p.pivot.z);
            mast.localPosition=p.pivot-Vector3.up*(p.pivot.y/2);
            mast.localScale=new Vector3(.17f,p.pivot.y,.17f);
            int shown=sim.Count+(sim.Finished?0:1);
            while(loose.Count<shown)
            {
                var a=sim.boxes[loose.Count];
                var shell=IndustrialModel.Bind("Carton",bay);
                shell.name=a.code;
                shell.localScale=new Vector3(a.FeedWidth/160f,a.height/120f,a.FeedLength/200f);
                loose.Add(shell);
            }
            for(int i=0;i<shown;i++)
            {
                if(i==sim.Count)
                {
                    var a=sim.Current;
                    loose[i].name=a.code;
                    loose[i].localScale=new Vector3(a.FeedWidth/160f,a.height/120f,a.FeedLength/200f);
                }
                loose[i].localPosition=i<sim.Count?sim.placed[i].center:p.center;
            }
            if(headset)return;
            cam.fieldOfView=39;
            if(wide || selected>=0)
            {
                cam.transform.position=Bay+new Vector3(-8.4f,6.5f,1.55f);
                cam.transform.LookAt(Bay+new Vector3(0,.4f,(sim.depth-1.1f)/2));
                return;
            }
            var look=Bay+new Vector3(p.tip.x,Mathf.Max(.45f,p.tip.y*.78f),p.tip.z-.15f);
            cam.transform.position=look+new Vector3(-2.65f,1.58f,-1.9f);
            cam.transform.LookAt(look);
        }
    }
}

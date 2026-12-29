using UnityEngine;
using System.Collections.Generic;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalView
    {
        public static readonly Vector3 Bay=new Vector3(0,0,62);
        Transform bay,targetSlot,reservation;
        DockModel directArm;
        readonly List<Transform> loose=new List<Transform>();
        int marked;

        public void CloseBay()
        {
            if(!bay)return;
            bay.gameObject.SetActive(false);
            if(Application.isPlaying)Object.Destroy(bay.gameObject);
            else Object.DestroyImmediate(bay.gameObject);
            loose.Clear();marked=0;
        }
        public DirectLoad OpenBay(int truck,int scenario)
        {
            CloseBay();
            var sim=new DirectLoad(order,truck,scenario);
            bay=Group(root,"Direct loading",Bay);
            float length=sim.depth;
            Part(bay,"Deck",new Vector3(0,-.05f,length/2),new Vector3(sim.width,.1f,length),Metal);
            Part(bay,"Dock",new Vector3(0,-.065f,-.65f),new Vector3(3,.13f,1.3f),Blue);
            Part(bay,"Infeed",new Vector3(DirectLoad.X,.2f,DirectLoad.Feed),new Vector3(.59f,.4f,.64f),Blue);
            for(int i=0;i<sim.fixtures.Count;i++)
            {
                if(i==0 || i==4)continue; // cutaway wall and ceiling, still checked by solver
                var b=sim.fixtures[i];
                Part(bay,"Fixture "+i,b.center,b.size,i>=8?"B83227":i==7?Blue:i==1 || i==3 || i==5?Gold:"DDE6EB");
            }
            for(int j=-1;j<=1;j+=2)
                Part(bay,"Guide",new Vector3(DirectLoad.RailX+j*.106f,.185f,(length-1.1f)/2),new Vector3(.028f,.01f,length+1.1f),Metal);
            for(float z=length-.32f;z>=.3f;z-=.6f)
            {
                Part(bay,"Pitch",new Vector3(DirectLoad.X,.001f,z-.29f),new Vector3(.61f,.002f,.014f),Blue);
                Part(bay,"Rib",new Vector3(sim.width/2-.01f,sim.height/2,z),new Vector3(.02f,sim.height,.024f),Metal);
            }
            targetSlot=Part(bay,"Target",Vector3.zero,new Vector3(.55f,.003f,.48f),Mint);
            reservation=Part(bay,"Next",Vector3.zero,targetSlot.localScale,Gold);
            directArm=new DockModel(bay);
            if(sim.pose.joints==null)
                directArm.Draw(new Vector3(DirectLoad.RailX,.35f,DirectLoad.Feed),
                    new RailFeed(new PortalOrder.Item{length=300,width=300,height=200,grams=1000}).joints,DirectLoad.Gap);
            DrawBay(sim);
            return sim;
        }
        public void DrawBay(DirectLoad sim,bool wide=false)
        {
            var p=sim.pose;
            targetSlot.gameObject.SetActive(!sim.Finished);
            targetSlot.localPosition=new Vector3(DirectLoad.X,.002f,sim.goal);
            reservation.gameObject.SetActive(sim.reserveNext);
            reservation.localPosition=targetSlot.localPosition-Vector3.forward*.6f;
            while(marked<sim.reserved.Count)
                Part(bay,"Reserved",new Vector3(DirectLoad.X,.002f,sim.reserved[marked++]),reservation.localScale,Gold);
            if(p.joints!=null)directArm.Draw(p.pivot,p.joints,DirectLoad.Gap);
            int shown=sim.Count+(sim.Finished?0:1);
            while(loose.Count<shown)
            {
                var a=sim.boxes[loose.Count];
                var shell=IndustrialModel.Bind("Carton",bay);
                shell.name=a.code;
                shell.localScale=new Vector3(a.FeedLength/160f,a.height/120f,a.FeedWidth/200f);
                loose.Add(shell);
            }
            for(int i=0;i<shown;i++)loose[i].localPosition=i<sim.Count?sim.placed[i].center:p.center;
            if(headset)return;
            cam.fieldOfView=39;
            if(wide)
            {
                cam.transform.position=Bay+new Vector3(-8.4f,6.5f,1.55f);
                cam.transform.LookAt(Bay+new Vector3(0,.4f,(sim.depth-1.1f)/2));
                return;
            }
            var look=Bay+new Vector3(.01f,.50f,p.joints==null?0:p.tip.z);
            cam.transform.position=look+new Vector3(-2.65f,1.58f,-1.9f);
            cam.transform.LookAt(look);
        }
    }
}

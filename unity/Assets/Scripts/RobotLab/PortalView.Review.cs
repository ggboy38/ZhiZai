using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalView
    {
        public static readonly Vector3 Table=new Vector3(6.8f,1.02f,-3.4f);
        public static readonly Vector3 TruckEye=new Vector3(0,0,30.6f);
        public int inspection {get;private set;}
        public int page {get;private set;}
        public int truckPage {get;private set;}
        public bool separated {get;private set;}
        public float scale=1,heading;
        PortalOrder order;
        Transform preview,load,centerPin,desk,lining;
        readonly List<Transform> previewTrays=new List<Transform>();
        readonly List<PortalOrder.Job> manifest=new List<PortalOrder.Job>();
        public PortalOrder.Route Route => order.routes[truckPage];
        public PortalOrder.Stop Stop => Route.steps[page];
        public string AuditInfo()
        {
            var s=Stop;
            string offset=s.boxes==0?"空车":$"横偏 {Mathf.Abs(ReviewCenter(page).z-order.vehicle.width*.0005f)*1000:F0} mm";
            return $"第 {Route.truck} 车   "+(page==0?"发车":$"第 {s.stop} 站卸后")+
                $"   {s.boxes} 箱\n{s.grams/1000f:F1} kg    {offset}";
        }
        public void Review(int mode,int truckDelta=0,int stepDelta=0,bool split=false)
        {
            CancelPallet();
            inspection=mode;
            if(preview)preview.gameObject.SetActive(mode!=0);
            if(desk)desk.gameObject.SetActive(mode==3);
            if(mode==0)return;
            if(truckDelta!=0)
            {
                truckPage=(truckPage+truckDelta+order.routes.Length)%order.routes.Length;
                page=0;
            }
            page=(page+stepDelta+Route.steps.Length)%Route.steps.Length;
            if(split)separated=!separated;
            if(mode==4)separated=false;
            var v=order.vehicle;
            if(!desk)
            {
                desk=Group(root,"Order review desk",Table);
                Part(desk,"Review table",new Vector3(0,-.045f,0),new Vector3(1.85f,.07f,.87f),Blue);
                Part(desk,"Edge light",new Vector3(0,-.036f,-.439f),new Vector3(1.82f,.014f,.008f),Mint);
                Part(desk,"Table column",new Vector3(0,-.57f,0),new Vector3(1.15f,1,.48f),Dark);
                desk.gameObject.SetActive(mode==3);
            }
            if(!preview || truckDelta!=0)
            {
                if(preview)
                {
                    preview.gameObject.SetActive(false);
                    if(Application.isPlaying)UnityEngine.Object.Destroy(preview.gameObject);
                    else UnityEngine.Object.DestroyImmediate(preview.gameObject);
                }
                preview=Group(root,"Plan review",Vector3.zero);
                load=Group(preview,"Body",V(-v.length*.5f,-v.width*.5f,0));
                Part(load,"Bed",V(v.length*.5f,v.width*.5f,-45),V(v.length,v.width,90),Metal);
                Part(load,"Front",V(-40,v.width*.5f,v.height*.5f),V(80,v.width,v.height),Blue);
                float h=v.door_height>0?Math.Min(v.height,v.door_height):v.height;
                float w=v.door_width>0?Math.Min(v.width,v.door_width):v.width;
                Part(load,"Header",V(v.length,v.width*.5f,h+45),V(65,w+140,90),Gold);
                foreach(int d in new[]{-1,1})
                {
                    Part(load,"Door post",V(v.length,v.width*.5f+d*(w*.5f+35),h*.5f),V(65,70,h),Gold);
                    Part(load,"Top rail",V(v.length*.5f,v.width*.5f+d*v.width*.5f,v.height),V(v.length,40,45),Blue);
                }
                lining=Group(load,"Interior",Vector3.zero);
                Part(lining,"Roof",V(v.length*.5f,v.width*.5f,v.height+25),V(v.length,v.width,50),"BCCEDA");
                Part(lining,"Approach",V(v.length+2100,v.width*.5f,-100),V(4200,v.width+8000,120),"526A77");
                for(int d=0;d<2;d++)
                {
                    float wall=d==0?-28:v.width+28;
                    Part(lining,"Side lining",V(v.length*.5f,wall,v.height*.5f),V(v.length,56,v.height),"A6BCC9");
                    for(int j=0;j<v.length;j+=600)
                    {
                        Part(lining,"Rib",V(j,wall+(d==0?28:-28),v.height*.5f),V(32,20,v.height),Metal);
                        Part(lining,"Work light",V(j+145,v.width*(d==0 ? .2f : .8f),v.height-8),V(256,84,12),"FAFFFF");
                    }
                }
                manifest.Clear();previewTrays.Clear();
                foreach(var j in order.jobs)
                {
                    if(j.truck!=Route.truck)continue;
                    manifest.Add(j);
                    var tray=Group(load,j.pallet,Vector3.zero);
                    previewTrays.Add(tray);
                    Part(tray,"Pallet",V(600,500,70),V(1200,1000,140),"AA8158");
                    string tint=new[]{"4285CF","25AB98","ED9931","5975AB","A085C3"}[j.stop%5];
                    foreach(var a in j.items)
                        Part(tray,a.code,V(a.x+a.length*.5f,a.y+a.width*.5f,a.z+a.height*.5f),
                            V(a.length-3,a.width-3,a.height-3),tint);
                }
                centerPin=Part(load,"Load centroid",Vector3.zero,V(80,80,1),"E93942");
                SetupPalletReview();
            }
            lining.gameObject.SetActive(mode==4);
            int boxes=0;
            var unloaded=new HashSet<string>();
            for(int i=1;i<=page;i++)unloaded.UnionWith(Route.steps[i].unload);
            for(int i=0;i<manifest.Count;i++)
            {
                var tray=previewTrays[i];
                tray.gameObject.SetActive(!unloaded.Contains(manifest[i].pallet));
                if(tray.gameObject.activeSelf)boxes+=manifest[i].items.Length;
                tray.localPosition=PalletPosition(i);
                if(separated)tray.localPosition+=V((tray.localPosition.x*1000+600-v.length*.5f)*.15f,
                    Mathf.Sign(tray.localPosition.z+.5f-v.width*.0005f)*480,0);
            }
            if(boxes!=Stop.boxes)throw new InvalidOperationException("UNLOAD COUNT MISMATCH");
            UpdateCenter();
            PoseReview();
        }

        public void PoseReview()
        {
            if(inspection==0)return;
            bool tabletop=inspection==3;
            preview.localPosition=tabletop?Table:TruckEye+Vector3.forward*(1.4f+truckLength*.0005f);
            preview.localRotation=Quaternion.Euler(0,tabletop?heading:90,0);
            preview.localScale=Vector3.one*(tabletop?1.47f*scale/(truckLength*.001f):1);
            if(tabletop && !separated && heldPallet<0 && Application.isPlaying)
            {
                for(int i=0;i<previewTrays.Count;i++)
                {
                    var tray=previewTrays[i];
                    tray.localPosition=Vector3.MoveTowards(tray.localPosition,PalletPosition(i),6f*Time.unscaledDeltaTime);
                }
            }
            if(headset)return;
            cam.transform.position=tabletop?Table+new Vector3(0,1.23f,-1.56f):TruckEye+Vector3.up*1.62f;
            cam.transform.LookAt(tabletop?Table+Vector3.up*.075f:TruckEye+new Vector3(0,1.12f,4));
            cam.fieldOfView=tabletop?46:84;
        }
    }
}

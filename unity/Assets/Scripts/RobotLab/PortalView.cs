using System.Collections.Generic;
using UnityEngine;

namespace ZhiZai.Robotics
{
    // Physical displays follow the joint state. Completed trays remain in the vehicle.
    public sealed partial class PortalView
    {
        readonly Transform root,bridge,slider,rod,pad;
        readonly Camera cam;
        readonly DockModel rail;
        readonly Transform gate,post,aimSpot,landing;
        RailFeed inspectionFeed;
        public void ShowLab(PortalOrder.Item item,int lane,RailSkill plan)
        {
            inspectionFeed=new RailFeed(item){obstruction=LabRoute.Gate(lane),sidePost=lane==2};
            if(plan==null){path.enabled=false;return;}
            var trial=new RailFeed(item){obstruction=inspectionFeed.obstruction,sidePost=inspectionFeed.sidePost};
            trial.Begin(plan);
            var points=new List<Vector3>();
            for(int k=0;k<3000 && !trial.ready;k++)
            {
                var error=trial.Step();
                if(error!=null)throw new System.InvalidOperationException(error);
                if(trial.held)points.Add(trial.tcp.position);
            }
            path.positionCount=points.Count;
            path.SetPositions(points.ToArray());
            path.startColor=path.endColor=Color.green;
            path.enabled=true;
        }
        public void HideLab()
        {
            inspectionFeed=null;path.enabled=false;path.positionCount=4;
        }
        readonly LineRenderer path;
        public void PreviewRoute(float height,float side,bool valid)
        {
            var f=cycle.feed;
            path.enabled=true;
            path.startColor=path.endColor=valid?Color.green:Color.red;
            path.SetPosition(0,f.tcp.position);
            path.SetPosition(1,f.Waypoint(false,height,side));
            path.SetPosition(2,f.Waypoint(true,height,side));
            path.SetPosition(3,f.Place+Vector3.up*f.clearance);
        }
        public Camera Camera => cam;
        public DockCycle cycle;
        public bool headset;
        readonly Dictionary<string, Material> materials=new Dictionary<string, Material>();
        readonly float truckLength;
        readonly List<Transform> trays=new List<Transform>();
        readonly List<Transform> boxes=new List<Transform>();
        Transform tray;
        int truck,mode;
        bool restored;
        float yaw=-24,pitch=28,zoom=1;
        const string Blue="19334B",Gold="ED9931",Metal="9BAEBB",Mint="25C6B0",Dark="102332";
        static Vector3 V(float x,float y,float z)=>new Vector3(x,z,y)*.001f;
        Transform Group(Transform parent,string name,Vector3 p)
        {
            var t=new GameObject(name).transform;
            t.SetParent(parent,false);t.localPosition=p;return t;
        }
        Transform Part(Transform parent,string name,Vector3 pos,Vector3 size,string color,bool round=false)
        {
            var t=GameObject.CreatePrimitive(round?PrimitiveType.Cylinder:PrimitiveType.Cube).transform;
            t.GetComponent<Collider>().enabled=false;
            t.name=name;t.SetParent(parent,false);t.localPosition=pos;
            t.localScale=round?new Vector3(size.x,size.y*.5f,size.z):size;
            if(!materials.TryGetValue(color,out var mat))
            {
                mat=new Material(Resources.Load<Material>("Solid"));
                ColorUtility.TryParseHtmlString("#"+color,out var rgb);
                mat.color=rgb;materials[color]=mat;
            }
            t.GetComponent<Renderer>().sharedMaterial=mat;
            return t;
        }
        public PortalView(Transform parent,PortalOrder order,bool dock=false)
        {
            root=parent;this.order=order;
            if(dock)mode=3;
            cam=Group(root,"Dock camera",Vector3.zero).gameObject.AddComponent<Camera>();
            cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.035f,.07f,.107f);
            cam.fieldOfView=39;cam.nearClipPlane=.04f;cam.farClipPlane=55;
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(.58f,.65f,.73f);
            var light=Group(root,"Bay light",Vector3.zero).gameObject.AddComponent<Light>();
            light.type=LightType.Directional;light.intensity=1.12f;light.shadowStrength=.52f;
            light.transform.rotation=Quaternion.Euler(56,-30,0);light.shadows=Application.platform==RuntimePlatform.Android?LightShadows.None:LightShadows.Soft;
            if(dock)
            {
                var fill=Group(root,"Cool fill",Vector3.zero).gameObject.AddComponent<Light>();
                fill.type=LightType.Directional;fill.intensity=.52f;
                fill.color=new Color(.75f,.86f,1f);fill.transform.rotation=Quaternion.Euler(35,134,0);
            }
            var v=order.vehicle;
            truckLength=v.length;
            Part(root,"Yard",V(-4000,500,-1160),V(38000,26000,120),"475761");
            Part(root,"Loading dock",V(4900,500,-590),V(10600,25000,1030),"62727C");
            for(int i=-20;i<12;i++)
            {
                Part(root,"Floor joint",V(i*850,500,i<0?-1099:-74),V(6,24600,2),"354553");
                if(i<0)foreach(int sign in new[]{-1,1})
                    Part(root,"Bay line",V(i*850,500+sign*1840,-1097),V(610,55,4),"DBCDA5");
            }
            for(int i=-13;i<=13;i++)
            {
                if(Mathf.Abs(i)<5)continue;
                Part(root,"Dock edge",V(-340,500+i*355,-73),V(118,350,6),i%2==0?Gold:Dark);
            }
            float nose=-480-v.length;
            Part(root,"Cab chassis",V(nose-980,500,-345),V(2250,2080,390),Blue);
            Part(root,"Cab",V(nose-1070,500,200),V(2020,2250,1060),"B8D4DD");
            Part(root,"Tinted glazing",V(nose-1050,500,1160),V(1910,2240,880),"1E495B");
            Part(root,"Roof",V(nose-1050,500,1650),V(2000,2260,150),"CCE2E7");
            Part(root,"Bumper",V(nose-2110,500,-240),V(160,2300,190),Blue);
            for(int i=0;i<5;i++)Part(root,"Grille",V(nose-2090,500,-59+i*95),V(40,1170,55),Dark);
            foreach(int sign in new[]{-1,1})
            {
                float edge=500+sign*1125;
                Part(root,"Door",V(nose-600,edge,1190),V(1040,50,940),"9CBFC9");
                Part(root,"Pillar",V(nose-1980,edge,1150),V(90,55,990),"D1E1E7");
                Part(root,"Livery",V(nose-1080,edge,530),V(1970,28,125),Mint);
                Part(root,"Handle",V(nose-540,edge+15*sign,858),V(220,42,55),Dark);
                Part(root,"Lamp",V(nose-2090,500+sign*855,100),V(46,360,130),Gold);
                Part(root,"Mirror",V(nose-1880,edge+sign*95,1040),V(160,180,370),Blue);
            }
            float mid=-400-v.length*.5f;
            var lanes=new HashSet<float>();
            foreach(var j in order.jobs)
            {
                if(!lanes.Add(j.dy))continue;
                foreach(float offset in new[]{-310f,310f})
                    Part(root,"Transfer rail",V(mid+200,500+j.dy+offset,-4),V(v.length+400,65,8),Dark);
            }
            Part(root,"Truck floor",V(mid,500,-50),V(v.length,v.width,100),"70808B");
            Part(root,"Front bulkhead",V(-430-v.length,500,v.height*.5f),V(60,v.width,v.height),Blue);
            foreach(int sign in new[]{-1,1})
            {
                float edge=500+sign*(v.width*.5f+25);
                Part(root,"Sill",V(mid,edge,0),V(v.length,50,85),Metal);
                Part(root,"Gate",V(-410,edge,v.height*.5f),V(60,60,v.height),Gold);
                Part(root,"Stripe",V(-408,edge-34,830),V(61,12,230),Dark);
                Part(root,"Frame",V(mid,edge-sign*180,-210),V(v.length,220,250),Blue);
                Part(root,"Rub rail",V(mid,edge,-58),V(v.length,65,118),"B9C8CC");
                for(int i=0;i<v.length/380;i++)Part(root,"Reflector",V(-560-i*380,edge+sign*35,-54),V(177,10,63),i%2==0?"D4543B":"F6F4E8");
                for(int i=0;i<4;i++)
                {
                    if(i>0 && v.length<3600 && i!=1)continue;
                    float axle=i==0?nose-1350:-970-(i-1)*1130;
                    float side=i==0?500+sign*990:edge-sign*122;
                    void Wheel(float d,float width,float off,string color)
                    {
                        var hub=Part(root,"Wheel",V(axle,side+off*sign,-625),V(d,d,width),color,true);
                        hub.localRotation=Quaternion.Euler(90,0,0);
                        hub.localScale=new Vector3(d*.001f,width*.0005f,d*.001f);
                    }
                    Wheel(950,285,0,"101820");Wheel(590,60,126,Metal);
                    Wheel(430,66,132,"424F57");Wheel(205,92,143,"BFCFD8");
                }
            }
            if(!dock)Part(root,"Door",V(-400,500,v.height+35),V(75,v.width+100,70),Metal);
            foreach(var w in order.walls)
            {
                var body=Group(root,"Exclusion post",V((w.left+w.right)*.5f,(w.low+w.high)*.5f,0));
                Part(body,"Guard",V(0,0,1000),V(w.right-w.left,w.high-w.low,2000),"BE5724");
                for(int j=0;j<4;j++)Part(body,"Warning",V(0,0,125+j*530),V(w.right-w.left+4,w.high-w.low+4,60),Gold);
            }
            foreach(int z in new[]{-980,1980})
            {
                foreach(int x in new[]{-160,dock?3480:3100})
                {
                    Part(root,"Column",V(x,z,1280),V(110,110,2560),Blue);
                    Part(root,"Base",V(x,z,100),V(180,180,330),Gold);
                }
                Part(root,"Longitudinal rail",V(dock?1660:1470,z,2490),V(dock?3840:3460,110,150),Blue);
                Part(root,"Linear bearing",V(dock?1660:1470,z,2570),V(dock?3840:3460,75,20),Metal);
            }
            bridge=Group(root,"J1",Vector3.zero);
            Part(bridge,"Crossbeam",V(0,500,2640),V(160,3140,160),Gold);
            Part(bridge,"Guide",V(88,500,2640),V(22,3100,55),Metal);
            slider=Group(bridge,"J2",Vector3.zero);
            Part(slider,"Carriage",V(0,0,2640),V(280,340,255),Blue);
            Part(slider,"Servo",V(0,0,2820),V(160,160,165),Metal,true);
            Part(slider,"Status",V(0,0,2920),V(90,90,45),Mint,true);
            rod=Part(slider,"J3",Vector3.zero,Vector3.one,Metal);
            pad=Group(slider,"J4",Vector3.zero);
            Part(pad,"Wrist",V(0,0,85),V(120,120,125),Dark,true);
            Part(pad,"Cup",V(0,0,14),V(138,138,28),Mint,true);
            Part(pad,"Heading",V(57,0,52),V(16,22,45),Gold);
            Part(root,"Infeed",V(2450,500,160),V(900,900,395),Blue);
            for(int i=0;i<12;i++)
            {
                var roller=Part(root,"Roller",V(2065+i*70,500,375),V(50,50,850),Metal,true);
                roller.localRotation=Quaternion.Euler(90,0,0);roller.localScale=new Vector3(.05f,.425f,.05f);
            }
            if(dock)
            {
                IndustrialModel.Depot(root);
                rail=new DockModel(root,v);
                gate=Part(root,"Retractable barrier",RailFeed.RaisedGate.center,RailFeed.RaisedGate.size,"E73A24");
                post=Part(root,"Side stop",LabRoute.Post.center,LabRoute.Post.size,Gold);
                post.gameObject.SetActive(false);
                gate.gameObject.SetActive(false);
                aimSpot=Part(root,"Recommended grip",Vector3.zero,new Vector3(.032f,.003f,.032f),Mint,true);
                aimSpot.gameObject.SetActive(false);
                landing=Group(root,"Landing zone",new Vector3(2.45f,RailFeed.Table+.005f,RailFeed.EndZ));
                for(int i=-1;i<=1;i+=2)
                {
                    Part(landing,"Side",new Vector3(.32f*i,0,0),new Vector3(.018f,.006f,.58f),Mint);
                    Part(landing,"Edge",new Vector3(0,0,.28f*i),new Vector3(.64f,.006f,.018f),Mint);
                }
                landing.gameObject.SetActive(false);
                path=Group(root,"Proposed path",Vector3.zero).gameObject.AddComponent<LineRenderer>();
                path.sharedMaterial=Resources.Load<Material>("Pointer");
                path.startWidth=path.endWidth=.012f;path.positionCount=4;path.enabled=false;
                Part(root,"Feed station",new Vector3(2.51f,.16f,-.72f),new Vector3(.72f,.43f,.7f),Blue);
                for(int i=0;i<10;i++)Part(root,"Feed roller",new Vector3(2.195f+i*.07f,.3875f,-.72f),
                    new Vector3(.061f,.025f,.68f),Metal);
                Part(root,"Rail guard",RailFeed.Guard.center,RailFeed.Guard.size,Gold);
                Part(root,"Track foundation",new Vector3(3.08f,.045f,-.10f),new Vector3(.47f,.24f,2.05f),Blue);
            }
            for(int i=0;i<6;i++)Part(root,"Table rail",V(100+i*200,500,-30),V(80,2600,60),Metal);
        }

        public void StartJob(PortalOrder.Job job)
        {
            if(truck!=job.truck)
            {
                foreach(var old in trays)Object.Destroy(old.gameObject);
                trays.Clear();truck=job.truck;
            }
            restored=false;
            tray=Group(root,job.pallet,Vector3.zero);trays.Add(tray);
            if(rail!=null)rail.Tray(tray);
            else for(int i=0;i<8;i++)Part(tray,"Deck",V(600,62.5f+125*i,126),V(1200,112,28),"BA8856");
            if(rail==null)for(int i=0;i<3;i++)
            {
                Part(tray,"Skid",V(600,60+i*440,15),V(1200,115,30),"916541");
                for(int j=0;j<3;j++)Part(tray,"Block",V(70+j*530,60+i*440,71),V(130,110,82),"AB794A");
            }
            boxes.Clear();
            foreach(var a in job.items)
            {
                var box=IndustrialModel.Bind("Carton",tray);
                box.name=a.code;box.localScale=new Vector3(a.FeedLength/160f,a.height/120f,a.FeedWidth/200f);
                box.gameObject.SetActive(false);boxes.Add(box);
            }
        }
        public void Restore(PortalOrder.Job job)
        {
            // Only for an already receipted pallet on opening a saved simulation.
            restored=true;
            tray.localPosition=V(job.dx,job.dy,0);
            for(int i=0;i<boxes.Count;i++)
            {
                var a=job.items[i];var box=boxes[i];box.gameObject.SetActive(true);
                box.localPosition=V(a.x+a.length*.5f,a.y+a.width*.5f,a.z+a.height*.5f);
                box.localRotation=Quaternion.Euler(0,a.rotated?90:0,0);
            }
        }
        // Render explicitly so a hidden Windows test window also has a valid framebuffer.
        public void Capture(string path)
        {
            var prior=RenderTexture.active;
            var old=cam.targetTexture;
            var target=RenderTexture.GetTemporary(1366,768,24,RenderTextureFormat.ARGB32);
            var texture=new Texture2D(1366,768,TextureFormat.RGB24,false);
            try
            {
                cam.targetTexture=target;cam.Render();RenderTexture.active=target;
                texture.ReadPixels(new Rect(0,0,1366,768),0,0);texture.Apply();
                var encoded=texture.EncodeToPNG();
                if(encoded.Length<28000)throw new System.InvalidOperationException("EMPTY CAMERA");
                System.IO.File.WriteAllBytes(path,encoded);
            }
            finally
            {
                cam.targetTexture=old;RenderTexture.active=prior;
                RenderTexture.ReleaseTemporary(target);
                if(Application.isPlaying)Object.Destroy(texture);else Object.DestroyImmediate(texture);
            }
        }
        public void Frame(int index){mode=index;zoom=1;}
        public void Next(){mode=(mode+1)%(rail==null?3:4);zoom=1;}
        public void Draw(PortalMotion m,bool complete)
        {
            bridge.localPosition=V(m.X,0,0);
            slider.localPosition=V(0,m.Y,0);
            rod.localScale=V(72,72,2600-m.Z);rod.localPosition=V(0,0,(2600+m.Z)*.5f);
            pad.localPosition=V(0,0,m.Z);pad.localRotation=Quaternion.Euler(0,m.Angle,0);
            if(!restored)
            {
                tray.localPosition=V(m.Depth,m.Side,0);
                // Resolve newly released cartons even if several simulation ticks share a frame.
                for(int i=0;i<boxes.Count && i<=m.index;i++)
                {
                    var a=m.job.items[i];var box=boxes[i];
                    box.gameObject.SetActive(true);
                    if(i<m.index)
                    {
                        box.localPosition=V(a.x+a.length*.5f,a.y+a.width*.5f,a.z+a.height*.5f);
                        box.localRotation=Quaternion.Euler(0,a.rotated?90:0,0);
                    }
                    else
                    {
                        box.localPosition=m.held?V(m.X,m.Y,m.Z-a.height*.5f):V(2450,500,400+a.height*.5f);
                        box.localRotation=Quaternion.Euler(0,m.held?m.Angle:0,0);
                    }
                }
            }
            if(gate)
            {
                var active=inspectionFeed!=null?inspectionFeed:cycle!=null && cycle.Active?cycle.feed:null;
                gate.gameObject.SetActive(active!=null && active.obstruction.HasValue);
                post.gameObject.SetActive(active!=null && active.sidePost);
                if(gate.gameObject.activeSelf)
                {
                    var shape=active.obstruction.Value;
                    gate.localPosition=shape.center;gate.localScale=shape.size;
                }
                if(inspectionFeed==null && (cycle==null || !cycle.RouteHold))path.enabled=false;
                bool carry=cycle!=null && cycle.Carrying;
                landing.gameObject.SetActive(carry || inspectionFeed!=null);
                if(carry)
                {
                    var f=cycle.feed;
                    path.enabled=true;
                    path.startColor=path.endColor=f.AtLanding?Color.green:Color.cyan;
                    var bottom=f.Center-Vector3.up*f.part.height*.0005f;
                    path.SetPosition(0,bottom);
                    path.SetPosition(1,new Vector3(bottom.x,landing.position.y,bottom.z));
                    path.SetPosition(2,landing.position);
                    path.SetPosition(3,landing.position+Vector3.up*.06f);
                }
                bool teach=cycle!=null && cycle.Preview;
                aimSpot.gameObject.SetActive(teach);
                if(teach)
                {
                    var f=cycle.feed;
                    float aim=f.part.training==CartonCase.Weighted?f.part.FeedLength*.000054f:0;
                    aimSpot.position=f.Pick+new Vector3(aim,.004f,0);
                    aimSpot.GetComponent<Renderer>().sharedMaterial=f.AssistedTarget(out _,out _)?materials[Mint]:materials["E73A24"];
                }
            }
            if(inspectionFeed!=null)
            {
                rail.Draw(inspectionFeed);
                boxes[m.index].localPosition=inspectionFeed.Center;
            }
            else if(cycle!=null && cycle.feed!=null)
            {
                rail.Draw(cycle.feed);
                if(cycle.Active)boxes[m.index].localPosition=cycle.feed.Center;
            }
            if(inspectionFeed==null && cycle!=null && m.index<boxes.Count && !cycle.Active && !m.held &&
                RailFeed.Accepts(m.job.items[m.index]) && cycle.feed?.part.code!=m.job.items[m.index].code)
                boxes[m.index].gameObject.SetActive(false);
            if(inspection!=0){PoseReview();return;}
            if(headset)return;
            cam.fieldOfView=39;
            if(Input.GetKeyDown(KeyCode.C))Next();
            if(Input.GetMouseButton(1))
            {
                yaw+=Input.GetAxis("Mouse X")*3;
                pitch=Mathf.Clamp(pitch-Input.GetAxis("Mouse Y")*3,7,88);
            }
            zoom=Mathf.Clamp(zoom-Input.mouseScrollDelta.y*.08f,.42f,2f);
            bool wide=mode==2 || (mode==0 && (complete || m.phase=="LOAD TRUCK"));
            var target=wide?V(-truckLength*.5f-710,500,580):mode==1?V(m.X,m.Y,m.Z-100):V(1250,500,1280);
            if(mode==3 && !wide)target=new Vector3(2.59f,.61f,-.18f);
            var r=Quaternion.Euler(wide?34:pitch,wide?yaw+9:mode==3?yaw+72:yaw,0);
            float radius=wide?truckLength*.001f+3.5f:mode==1?2.5f:mode==3?2.85f:5.6f;
            cam.transform.SetPositionAndRotation(target-r*Vector3.forward*radius*zoom,r);
        }
    }
}

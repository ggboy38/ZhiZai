using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZhiZai.Robotics
{
    public sealed class StationView
    {
        public readonly Transform root;
        public readonly Camera camera;
        public readonly Vector3 origin = new Vector3(0,.88f,1.05f);
        public readonly LineRenderer ray;
        readonly Dictionary<string,Material> mats = new Dictionary<string,Material>();
        readonly Transform[] pivots=new Transform[6];
        readonly Transform[] parcels;
        readonly TextMesh board;
        readonly Transform cursor;
        readonly LineRenderer trace;
        readonly Cell cell;
        readonly Queue<Vector3> trail=new Queue<Vector3>();
        const string Dark="172E40",Steel="446377",White="E8F2F4",Amber="F9A13B",Mint="3DE1BC";

        Transform Part(Transform parent,string name,Vector3 pos,Vector3 size,string color,
            PrimitiveType shape=PrimitiveType.Cube,bool click=false)
        {
            var t=GameObject.CreatePrimitive(shape).transform;
            t.name=name;t.SetParent(parent,false);t.localPosition=pos;t.localScale=size;
            if (!click) t.GetComponent<Collider>().enabled=false;
            if (!mats.TryGetValue(color,out var m))
            {
                m=new Material(Resources.Load<Material>("Solid"));
                ColorUtility.TryParseHtmlString("#"+color,out var rgb);
                m.color=rgb;mats[color]=m;
            }
            t.GetComponent<Renderer>().sharedMaterial=m;
            return t;
        }

        TextMesh Text(Transform parent,Vector3 p,string value,float h,bool centered=false)
        {
            var t=new GameObject("Legend",typeof(TextMesh)).GetComponent<TextMesh>();
            t.transform.SetParent(parent,false);t.transform.localPosition=p;
            t.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.GetComponent<MeshRenderer>().sharedMaterial=t.font.material;
            t.characterSize=h*.165f;t.fontSize=64;
            t.anchor=centered ? TextAnchor.MiddleCenter : TextAnchor.UpperLeft;
            t.text=value;return t;
        }

        LineRenderer Line(float width,Color color)
        {
            var l=new GameObject("Guide",typeof(LineRenderer)).GetComponent<LineRenderer>();
            l.transform.SetParent(root,false);l.sharedMaterial=Resources.Load<Material>("Pointer");
            l.startWidth=l.endWidth=width;l.startColor=l.endColor=color;
            l.positionCount=0;return l;
        }

        public StationView(Transform parent,Cell c, Action<string> action)
        {
            cell=c;
            root=new GameObject("Cell / m").transform;root.SetParent(parent,false);root.position=origin;
            camera=new GameObject("Lab Camera",typeof(Camera),typeof(AudioListener)).GetComponent<Camera>();
            camera.transform.SetParent(root,false);
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.035f,.071f,.106f);
            camera.nearClipPlane=.022f; camera.farClipPlane=30;camera.fieldOfView=43;
            var light=new GameObject("Softbox",typeof(Light)).GetComponent<Light>();
            light.transform.SetParent(root,false);light.transform.rotation=Quaternion.Euler(55,-25,0);
            light.type=LightType.Directional;light.intensity=1.1f;
            ray=Line(.003f,Color.cyan); trace=Line(.0024f,new Color(.3f,.98f,.83f));
            Part(root,"Deck",new Vector3(0,-.035f,.34f),new Vector3(1.47f,.07f,1.04f),Steel);
            Part(root,"Plinth",new Vector3(0,-.475f,.34f),new Vector3(1.28f,.81f,.78f),Dark);
            Part(root,"Feed",new Vector3(-.34f,-.006f,.405f),new Vector3(.55f,.012f,.52f),"2E485C");
            Part(root,"Pallet",new Vector3(.34f,-.006f,.405f),new Vector3(.55f,.012f,.52f),"245755");
            for(int i=-6;i<=6;i++)
                Part(root,"Ruler",new Vector3(i*.1f,.001f,.105f),new Vector3(.002f,.002f,.025f),White);
            if (c.guarded) Part(root,"Barrier",c.fence.center,c.fence.size,"D34E3D");
            parcels=new Transform[c.items.Length];
            for(int i=0;i<parcels.Length;i++)
            {
                var b=c.items[i];
                var box=parcels[i]=new GameObject(b.code).transform;
                box.SetParent(root,false);
                Part(box,"Package",Vector3.zero,b.size,i==0?"CB8245":"B26A35");
                Part(box,"Seal",Vector3.zero,new Vector3(.022f,b.size.y+.0006f,b.size.z+.0006f),"F6C07F");
                Text(box,new Vector3(0,0,-b.size.z*.5f-.001f),b.code,.021f,true);
                foreach(int k in new[]{-1,1})
                {
                    float x=b.goal.x,z=b.goal.z;
                    Part(root,"Slot",new Vector3(x+k*b.size.x*.5f,.001f,z),new Vector3(.005f,.002f,b.size.z),Mint);
                    Part(root,"Slot",new Vector3(x,.001f,z+k*b.size.z*.5f),new Vector3(b.size.x,.002f,.005f),Mint);
                }
                Text(root,new Vector3(b.goal.x,.003f,b.goal.z-b.size.z*.5f-.04f),b.code,.018f,true)
                    .transform.rotation=Quaternion.Euler(90,0,0);
            }
            for(int i=0;i<6;i++)
            {
                var pivot=pivots[i]=new GameObject("J"+(i+1)).transform;
                pivot.SetParent(i==0 ? root : pivots[i-1],false);
                pivot.localPosition=i==0 ? Vector3.zero : Arm.Link[i-1];
                if(i==0) Part(pivot,"Column",Arm.Link[0]/2,new Vector3(.118f,.115f,.118f),Dark,PrimitiveType.Cylinder);
                if(i==1 || i==2)
                {
                    Part(pivot,"Joint",Vector3.zero,Vector3.one*.076f,Dark,PrimitiveType.Sphere);
                    Part(pivot,"Beam",Arm.Link[i]/2,new Vector3(.051f,.05f,Arm.Link[i].z),Amber);
                    Part(pivot,"Inset",Arm.Link[i]/2+Vector3.up*.025f,
                        new Vector3(.024f,.002f,Arm.Link[i].z*.66f),Dark);
                }
                if(i==3) Part(pivot,"Wrist",Vector3.zero,Vector3.one*.072f,White,PrimitiveType.Sphere);
                if(i==5)
                {
                    Part(pivot,"Stem",Vector3.down*.06f,new Vector3(.032f,.05f,.032f),Dark,PrimitiveType.Cylinder);
                    Part(pivot,"Vacuum",Vector3.down*.114f,new Vector3(.056f,.006f,.056f),Mint,PrimitiveType.Cylinder);
                    Part(pivot,"Roll mark",new Vector3(0,-.114f,-.023f),new Vector3(.009f,.009f,.01f),White);
                }
            }
            cursor=Part(root,"TCP goal",Vector3.zero,Vector3.one*.014f,Mint,PrimitiveType.Sphere);
            Part(root,"Panel",new Vector3(0,.70f,.81f),new Vector3(1.46f,.32f,.035f),Dark);
            board=Text(root,new Vector3(-.69f,.835f,.787f),"",.032f);
            string[] keys={"AUTO","TAKE","TEACH","STOP","PLAY","RESET","PAUSE","SCENE","SYNC","BACK"};
            for(int i=0;i<keys.Length;i++)
            {
                string key=keys[i];
                var p=new Vector3((i%5-2)*.286f,-.048f-.102f*(i/5),-.204f);
                Part(root,key,p,new Vector3(.272f,.092f,.035f),i==0||i==2?"0A776D":Dark,
                    PrimitiveType.Cube,true).gameObject.AddComponent<WorldButton>().Action=()=>action(key);
                Text(root,p+Vector3.back*.02f,key,.026f,true);
            }
        }

        public void Draw(string text)
        {
            for(int i=0;i<6;i++) pivots[i].localRotation=Arm.Turn(i,cell.joints[i]);
            for(int i=0;i<parcels.Length;i++)
            {
                parcels[i].localPosition=cell.items[i].pose.position;
                parcels[i].localRotation=cell.items[i].pose.rotation;
            }
            board.text=text;
            cursor.gameObject.SetActive(!cell.done);
            if (!cell.done) cursor.localPosition=cell.current.Contact(cell.holding);
            var tip=origin+cell.tool.position;
            if (cell.distance==0) trail.Clear();
            if (trail.Count==0 || (trace.GetPosition(trace.positionCount-1)-tip).sqrMagnitude>.000025f)
            {
                trail.Enqueue(tip);if(trail.Count>110) trail.Dequeue();
                trace.positionCount=trail.Count;trace.SetPositions(trail.ToArray());
            }
        }

        public void Dispose()
        {
            root.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(root.gameObject);
            foreach(var mat in mats.Values) UnityEngine.Object.Destroy(mat);
        }
    }
}

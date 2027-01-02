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
        readonly TextMesh[] board=new TextMesh[5];
        readonly Transform cursor;
        readonly LineRenderer trace;
        readonly Cell cell;
        readonly Material station;
        Material legend;
        readonly Queue<Vector3> trail=new Queue<Vector3>();
        const string Mint="3DE1BC";

        Transform Part(Transform parent,string name,Vector3 pos,Vector3 size,string color,
            PrimitiveType shape=PrimitiveType.Cube)
        {
            var t=GameObject.CreatePrimitive(shape).transform;
            t.name=name;t.SetParent(parent,false);t.localPosition=pos;t.localScale=size;
            t.GetComponent<Collider>().enabled=false;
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
            t.gameObject.layer=5;
            t.transform.SetParent(parent,false);t.transform.localPosition=p;
            t.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if(!legend) legend=new Material(Resources.Load<Shader>("CellLegend"));
            legend.mainTexture=t.font.material.mainTexture;
            t.GetComponent<MeshRenderer>().sharedMaterial=legend;
            t.characterSize=h*.165f;t.fontSize=64;
            t.anchor=centered ? TextAnchor.MiddleCenter : TextAnchor.UpperLeft;
            t.text=value;return t;
        }

        LineRenderer Line(float width,Color color)
        {
            var l=new GameObject("Guide",typeof(LineRenderer)).GetComponent<LineRenderer>();
            l.gameObject.layer=5;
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
            camera.nearClipPlane=.022f; camera.farClipPlane=30;camera.fieldOfView=36;
            var light=new GameObject("Softbox",typeof(Light)).GetComponent<Light>();
            light.transform.SetParent(root,false);light.transform.rotation=Quaternion.Euler(55,-25,0);
            light.type=LightType.Directional;light.intensity=1.1f;
            light.shadows=Application.isMobilePlatform ? LightShadows.Hard : LightShadows.Soft;
            light.shadowBias=.08f;light.shadowNormalBias=.25f;
            ray=Line(.003f,Color.cyan); trace=Line(.0024f,new Color(.3f,.98f,.83f));
            IndustrialModel.Bind("Room",root);
            station=IndustrialModel.Bind("Cell",root).GetComponent<MeshRenderer>().material;
            if(c.guarded)
            {
                var fence=IndustrialModel.Bind("Barrier",root);
                fence.localPosition=c.fence.center-Vector3.up*c.fence.extents.y;
                var size=c.fence.size;
                fence.localScale=new Vector3(size.x/.04f,size.y/.24f,size.z/.2f);
            }
            parcels=new Transform[c.items.Length];
            for(int i=0;i<parcels.Length;i++)
            {
                var b=c.items[i];
                var box=parcels[i]=new GameObject(b.code).transform;
                box.SetParent(root,false);
                IndustrialModel.Bind(b.code,box);
                var target=new GameObject("Target").transform;
                target.SetParent(root,false);
                target.localPosition=new Vector3(b.goal.x,0,b.goal.z);
                target.localRotation=b.angle;
                foreach(int k in new[]{-1,1})
                {
                    Part(target,"Slot",new Vector3(k*b.size.x*.5f,.001f,0),new Vector3(.005f,.002f,b.size.z),Mint);
                    Part(target,"Slot",new Vector3(0,.001f,k*b.size.z*.5f),new Vector3(b.size.x,.002f,.005f),Mint);
                    Part(target,"Arrow",new Vector3(k*.009f,.002f,b.size.z/2+.028f),
                        new Vector3(.005f,.002f,.03f),"FFAA11").localRotation=Quaternion.Euler(0,-k*40,0);
                }
            }
            for(int i=0;i<6;i++)
            {
                var pivot=pivots[i]=IndustrialModel.Bind("J"+(i+1),i==0 ? root : pivots[i-1]);
                pivot.localPosition=i==0 ? Vector3.zero : Arm.Link[i-1];
            }
            cursor=Part(root,"TCP goal",Vector3.zero,Vector3.one*.014f,Mint,PrimitiveType.Sphere);
            cursor.gameObject.layer=5;
            for(int i=0;i<board.Length;i++)
            {
                board[i]=Text(root,new Vector3(.199f,.693f-i*.042f,.76f),"",.025f);
                if(i==1 || i==2) board[i].color=new Color(.36f,1,.91f);
            }
            string[] keys={"PRACTICE","RECORD","PAUSE","STOP","PLAY","TASK","FETCH","SYNC","RESET","FAIL"};
            for(int i=0;i<keys.Length;i++)
            {
                string key=keys[i];
                var p=new Vector3((i%5-2)*.245f,-.061f-.086f*(i/5),-.236f);
                var button=new GameObject(key,typeof(BoxCollider),typeof(WorldButton));
                button.transform.SetParent(root,false);
                button.transform.localPosition=p;
                button.GetComponent<BoxCollider>().size=new Vector3(.22f,.066f,.012f);
                button.GetComponent<WorldButton>().Action=()=>action(key);
                Text(root,p+Vector3.back*.007f,key,.022f,true);
            }
        }

        public void Draw(Phase phase,string mode,string task,string offset,string status,string info)
        {
            station.SetFloat("_Lamp",phase==Phase.Failed ? .495f :
                phase==Phase.Paused ? .439f : .383f);
            board[3].color=phase==Phase.Paused ? new Color(1,.68f,.2f) : Color.white;
            for(int i=0;i<6;i++) pivots[i].localRotation=Arm.Turn(i,cell.joints[i]);
            for(int i=0;i<parcels.Length;i++)
            {
                parcels[i].localPosition=cell.items[i].pose.position;
                parcels[i].localRotation=cell.items[i].pose.rotation;
                if(i>1) continue;
                Vector3 p=parcels[i].localPosition;
                Vector3 size=cell.items[i].size;
                station.SetVector(i==0?"_Box0":"_Box1",new Vector4(p.x,p.z,size.x*.5f,size.z*.5f));
                station.SetFloat(i==0?"_Contact0":"_Contact1",Mathf.Clamp01(1-(p.y-size.y*.5f)*9));
            }
            SetLine(0,mode);
            SetLine(1,task);
            SetLine(2,offset);
            SetLine(3,status);
            SetLine(4,info);
            cursor.gameObject.SetActive(!cell.done);
            if (!cell.done) cursor.localPosition=cell.Dock.position;
            var tip=origin+cell.tool.position;
            if (cell.distance==0) trail.Clear();
            if (trail.Count==0 || (trace.GetPosition(trace.positionCount-1)-tip).sqrMagnitude>.000025f)
            {
                trail.Enqueue(tip);if(trail.Count>110) trail.Dequeue();
                trace.positionCount=trail.Count;trace.SetPositions(trail.ToArray());
            }
        }

        public void Show(State state)
        {
            for(int i=0;i<6;i++)pivots[i].localRotation=Arm.Turn(i,state.q[i]);
            var pose=State.PoseOf(state.cargo);
            parcels[0].SetLocalPositionAndRotation(pose.position,pose.rotation);
            cursor.gameObject.SetActive(false);trace.enabled=false;
            station.SetVector("_Box0",new Vector4(pose.position.x,pose.position.z,
                cell.current.size.x*.5f,cell.current.size.z*.5f));
            station.SetFloat("_Contact0",Mathf.Clamp01(1-(pose.position.y-cell.current.size.y*.5f)*9));
        }
        void SetLine(int index,string value)
        {
            var label=board[index];
            if(label.text==value) return;
            label.text=value;
            label.characterSize=.165f*Mathf.Min(.026f,.76f/Mathf.Max(1,value.Length));
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(station);
            UnityEngine.Object.Destroy(legend);
            root.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(root.gameObject);
            foreach(var mat in mats.Values) UnityEngine.Object.Destroy(mat);
        }
    }
}

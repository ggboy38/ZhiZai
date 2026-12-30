using System;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ZhiZai.Robotics
{
    // Reuse individual FBX components only. Remove authored pose and convert Blender axes once.
    public sealed class DockModel
    {
        static readonly Quaternion Basis=Quaternion.Euler(0,180,0)*Quaternion.Euler(-90,0,0);
        readonly Transform[] link=new Transform[6];
        readonly Transform mount,bar,left,right;
        readonly Transform pallet;
        public readonly Transform tcp;
        static Transform Mesh(Transform source,string key,Transform parent)
        {
            var node=Array.Find(source.GetComponentsInChildren<Transform>(true),t=>t.name==key+"_Geo");
            if(!node)throw new InvalidOperationException("MISSING MESH "+key);
            var clone=Object.Instantiate(node,parent,false);
            clone.name=key;
            clone.localRotation=Basis;
            return clone;
        }
        static Transform Asset(string id) => Resources.Load<GameObject>("Dock/"+id).transform;

        public DockModel(Transform root)
        {
            var rail=Asset("03_Rail_R6");
            var vacuum=Asset("02_Vacuum");
            mount=Mesh(rail,"Rail_Carriage",root);
            for(int i=0;i<6;i++)link[i]=Mesh(vacuum,"J"+(i+1),root);
            bar=Mesh(vacuum,"Dual_Tool",root);
            left=Mesh(vacuum,"Cup_L",root);right=Mesh(vacuum,"Cup_R",root);
            tcp=new GameObject("Dual_TCP").transform;tcp.SetParent(root,false);
        }

        public DockModel(Transform root,PortalOrder.Truck truck):this(root)
        {
            var door=Asset("01A_Door_1500");
            pallet=door;
            var track=Mesh(Asset("03_Rail_R6"),"Linear_Track",root);
            track.localPosition=new Vector3(RailFeed.BaseX,RailFeed.BaseY-.177f,1f);
            float width=(truck.door_width>0?Math.Min(truck.width,truck.door_width):truck.width)*.001f;
            float height=(truck.door_height>0?Math.Min(truck.height,truck.door_height):truck.height)*.001f;
            var header=Mesh(door,"Door_Header",root);
            header.localPosition=new Vector3(-.4f,height,.5f);
            header.localRotation=Quaternion.Euler(0,-90,0)*Basis;
            header.localScale=new Vector3(width/2.438f,1,1);
            if(truck.height*.001f-height>.102f)
            {
                var shutter=Mesh(door,"Telescoping_Shutter",root);
                shutter.localPosition=new Vector3(-.4f,truck.height*.001f,.5f);
                shutter.localRotation=header.localRotation;
                shutter.localScale=new Vector3(width/2.425f,1,truck.height*.001f-height-.102f);
            }
            var idle=new RailFeed(new PortalOrder.Item{length=300,width=300,height=200,grams=1000});
            Draw(idle);
        }

        public void Tray(Transform tray)
        {
            var deck=Mesh(pallet,"Pallet_T009",tray);
            deck.localRotation=Quaternion.Euler(0,90,0)*Basis;
            deck.localPosition=new Vector3(.60f,0,.50f);
        }

        public void Draw(RailFeed feed) => Draw(feed.Pivot,feed.joints,feed.spacing);
        public void Draw(Vector3 pos,float[] joints,float spacing)
        {
            Draw(pos,joints,spacing,RailFeed.Facing);
        }
        public void Draw(Vector3 pos,float[] joints,float spacing,Quaternion rot)
        {
            mount.localPosition=pos-Vector3.up*.008f;
            for(int i=0;i<6;i++)
            {
                rot*=Arm.Turn(i,joints[i]);
                link[i].localPosition=pos;
                link[i].localRotation=rot*Basis;
                if(i<5)pos+=rot*Arm.Link[i];
            }
            bar.localPosition=pos;
            var d=rot*Vector3.right*(spacing*.5f);
            left.localPosition=pos-d;right.localPosition=pos+d;
            bar.localRotation=left.localRotation=right.localRotation=rot*Basis;
            tcp.localPosition=pos-rot*Vector3.up*.146f;
            tcp.localRotation=rot;
        }
    }
}

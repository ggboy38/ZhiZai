using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZhiZai.Robotics
{
    // The Blender exporter splits meshes at mechanical joints. All parts
    // share one shader, even though their source objects use different metals.
    public static class IndustrialModel
    {
        static readonly Dictionary<string, Mesh> mesh = new Dictionary<string, Mesh>();
        static Material finish;

        public static void Load()
        {
            if (finish && mesh.Count>=10) return;
            var source = Resources.Load<TextAsset>("Industrial");
            var shader = Resources.Load<Shader>("CellFinish");
            if (!source || !shader || (!shader.isSupported && SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Null))
                throw new InvalidOperationException("Industrial model or surface shader unavailable.");
            Read(source,10);
            foreach(var key in new[]{"Room","Cell","Barrier","Carton","J1","J2","J3","J4","J5","J6"})
                if(!mesh.ContainsKey(key))throw new InvalidDataException("Missing mesh "+key);
            finish=new Material(shader);
            Debug.Log("INDUSTRIAL_READY: 10 component meshes");
        }
        static void Read(TextAsset source,int count)
        {
            using (var stream = new MemoryStream(source.bytes, false))
            using (var reader = new BinaryReader(stream, Encoding.ASCII))
            {
                if (reader.ReadUInt32()!=0x314D5A5A || reader.ReadInt32()!=count)
                    throw new InvalidDataException("Unknown workstation model");
                for (int part=0;part<count;part++)
                {
                    string name = reader.ReadString();
                    int n=reader.ReadInt32(), indices=reader.ReadInt32();
                    if (n<3 || n>65535 || indices<3 || indices>300000 || indices%3!=0)
                        throw new InvalidDataException("Invalid mesh "+name);
                    var points=new Vector3[n];
                    var normals=new Vector3[n];
                    var colors=new Color32[n];
                    var features=new Vector2[n];
                    for (int i=0;i<n;i++)
                    {
                        points[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                        normals[i]=new Vector3(reader.ReadSByte(),reader.ReadSByte(),reader.ReadSByte()).normalized;
                        colors[i]=new Color32(reader.ReadByte(),reader.ReadByte(),reader.ReadByte(),reader.ReadByte());
                        features[i]=new Vector2(reader.ReadByte()/255f,reader.ReadByte()/255f);
                    }
                    var triangles=new int[indices];
                    for(int i=0;i<indices;i++)
                    {
                        triangles[i]=reader.ReadUInt16();
                        if(triangles[i]>=n) throw new InvalidDataException("Invalid index "+name);
                    }
                    var model=new Mesh {name=name,vertices=points,normals=normals,colors32=colors,uv=features,
                        triangles=triangles};
                    model.RecalculateBounds();
                    model.UploadMeshData(true);
                    mesh[name]=model;
                }
                if(stream.Position!=stream.Length) throw new InvalidDataException("Trailing mesh data");
            }
        }
        public static void Depot(Transform root)
        {
            Load();
            if(!mesh.ContainsKey("Bays"))Read(Resources.Load<TextAsset>("Depot"),3);
            foreach(string part in new[]{"Hall","Racks","Bays"})
                Bind(part,root).GetComponent<MeshRenderer>().shadowCastingMode=ShadowCastingMode.Off;
        }

        public static void Workshop(Transform parent,Vector3 dimensions)
        {
            Load();
            if(!mesh.ContainsKey("Workshop"))Read(Resources.Load<TextAsset>("VrDock"),2);
            Bind("Workshop",parent).GetComponent<MeshRenderer>().shadowCastingMode=ShadowCastingMode.Off;
            Bind("Liner",parent).localScale=dimensions;
        }

        public static Transform Bind(string key, Transform parent)
        {
            Load();
            var obj=new GameObject(key,typeof(MeshFilter),typeof(MeshRenderer));
            obj.transform.SetParent(parent,false);
            obj.GetComponent<MeshFilter>().sharedMesh=mesh[key];
            var r=obj.GetComponent<MeshRenderer>();
            r.sharedMaterial=finish;
            r.shadowCastingMode=key=="Room" ? ShadowCastingMode.Off : ShadowCastingMode.On;
            // No mesh colliders. The cell uses the same metric primitives for
            // both live commands and replay, independent of display detail.
            return obj.transform;
        }
    }
}

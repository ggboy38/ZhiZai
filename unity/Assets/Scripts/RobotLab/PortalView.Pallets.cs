using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalView
    {
        readonly Dictionary<PortalOrder.Job,float> palletSlots=new Dictionary<PortalOrder.Job,float>();
        int[] palletMass;
        float[] palletTop;
        int[] unloadPage;
        Transform pickFrame,dropFrame,pointerTip;
        LineRenderer palletPointer;
        static readonly Color AimColor=new Color(.28f,.69f,1);
        static readonly Color HitColor=new Color(.28f,.98f,.79f);
        int heldPallet=-1,swapTarget=-1,hoveredPallet=-1;
        Vector3 grabHand,dragPosition;
        PortalOrder.Job fromJob,toJob;
        public bool HasSwap => fromJob!=null;
        public string First => fromJob.pallet;
        public string Second => toJob.pallet;
        public float Before {get;private set;}
        bool Available(int i) => !manifest[i].done && !manifest[i].started;
        void PreviewPair(int a,int b)
        {
            if(HasSwap || !Available(a) || !Available(b) || a==b || manifest[a].dx!=manifest[b].dx)
                throw new InvalidOperationException("LOCKED SLOT");
            Before=MaxReviewOffset();
            fromJob=manifest[a];toJob=manifest[b];
            palletSlots[fromJob]=toJob.dy;
            palletSlots[toJob]=fromJob.dy;
        }
        public bool SuggestSwap()
        {
            if(HasSwap || !CanGrabPallet || HoldingPallet)return false;
            int a=-1,b=-1;
            float best=MaxReviewOffset();
            for(int i=0;i<manifest.Count;i++)
                for(int j=i+1;j<manifest.Count;j++)
                {
                    if(!Available(i) || !Available(j) || manifest[i].dx!=manifest[j].dx)continue;
                    palletSlots[manifest[i]]=manifest[j].dy;
                    palletSlots[manifest[j]]=manifest[i].dy;
                    float score=MaxReviewOffset();
                    palletSlots.Clear();
                    if(score<best-.01f){best=score;a=i;b=j;}
                }
            if(a<0)return false;
            PreviewPair(a,b);Review(3);
            return true;
        }
        public void EndSwap(bool commit)
        {
            if(!HasSwap)return;
            if(commit)
            {
                for(int k=0;k<Route.steps.Length;k++)
                    if(Route.steps[k].boxes>0)Route.steps[k].center[1]=ReviewCenter(k).z*1000;
                foreach(var j in new[]{fromJob,toJob})
                {
                    j.dy=palletSlots[j];
                    var moves=new List<PortalOrder.Move>(j.moves);
                    moves.RemoveAll(m=>m.axis==4);
                    if(j.dy!=0)moves.Insert(moves.Count-1,new PortalOrder.Move{axis=4,target=(int)(j.dy*2),op="move"});
                    j.moves=moves.ToArray();
                }
            }
            palletSlots.Clear();fromJob=toJob=null;
            Review(3);
        }
        public bool HoldingPallet => heldPallet>=0;
        public bool CanGrabPallet => inspection==3 && page==0 && !separated;

        void SetupPalletReview()
        {
            var dispatch=Route.steps[0];
            int cargo=0;
            palletMass=new int[manifest.Count];
            palletTop=new float[manifest.Count];
            unloadPage=new int[manifest.Count];
            for(int i=0;i<manifest.Count;i++)
            {
                var job=manifest[i];
                foreach(var item in job.items)
                {
                    palletMass[i]+=item.grams;
                    palletTop[i]=Mathf.Max(palletTop[i],(item.z+item.height)*.001f);
                }
                cargo+=palletMass[i];
                int step=1;
                while(step<Route.steps.Length && Array.IndexOf(Route.steps[step].unload,job.pallet)<0)step++;
                unloadPage[i]=step;
            }
            if(manifest.Count!=dispatch.pallets || manifest.Count==0 || cargo>dispatch.grams ||
                (dispatch.grams-cargo)%manifest.Count!=0)
                throw new InvalidOperationException("INVALID PALLET MASS");
            int tare=(dispatch.grams-cargo)/manifest.Count;
            for(int i=0;i<palletMass.Length;i++)palletMass[i]+=tare;
            Part(load,"Vehicle centerline",V(order.vehicle.length*.5f,order.vehicle.width*.5f,3),
                V(order.vehicle.length,18,6),"D7E4F0");
            pickFrame=PalletFrame("Selected pallet", "36A9FF");
            dropFrame=PalletFrame("Swap destination", Mint);
            palletPointer=Group(preview,"Pallet pointer",Vector3.zero).gameObject.AddComponent<LineRenderer>();
            palletPointer.sharedMaterial=Resources.Load<Material>("Pointer");
            palletPointer.startWidth=.009f;
            palletPointer.endWidth=.005f;
            palletPointer.useWorldSpace=true;
            palletPointer.positionCount=2;
            palletPointer.shadowCastingMode=ShadowCastingMode.Off;
            palletPointer.receiveShadows=false;
            pointerTip=Part(preview,"Pallet pointer tip",Vector3.zero,V(95,95,95),"66CFFF",true);
            CancelPallet();
        }

        Transform PalletFrame(string name,string color)
        {
            var frame=Group(load,name,Vector3.zero);
            foreach(float edge in new[]{0f,1f})
            {
                Part(frame,"Long edge",V(600,edge*1000,8),V(1230,24,16),color);
                Part(frame,"End edge",V(edge*1200,500,8),V(24,1030,16),color);
            }
            return frame;
        }

        Vector3 PalletPosition(int i)
        {
            var job=manifest[i];
            float y=palletSlots.TryGetValue(job,out float slot)?slot:job.dy;
            return V(job.dx+order.vehicle.length+400,y-500+order.vehicle.width*.5f,0);
        }

        Vector3 ReviewCenter(int step)
        {
            var snapshot=Route.steps[step];
            if(snapshot.center==null || snapshot.center.Length!=3)
                throw new InvalidOperationException("MISSING CENTER");
            // Only pallet translations change the moment. The original snapshot already includes
            // box positions and the empty pallets, which all use the same tare in this order.
            var center=V(snapshot.center[0],snapshot.center[1],snapshot.center[2]);
            for(int i=0;i<manifest.Count;i++)
            {
                if(unloadPage[i]<=step)continue;
                var job=manifest[i];
                var original=V(job.dx+order.vehicle.length+400,job.dy-500+order.vehicle.width*.5f,0);
                var position=i==heldPallet?dragPosition:i==swapTarget?PalletPosition(heldPallet):PalletPosition(i);
                position.y=0;
                center+=(position-original)*(palletMass[i]/(float)snapshot.grams);
            }
            return center;
        }

        public float ReviewOffset(int step) => Mathf.Abs(ReviewCenter(step).z*1000-order.vehicle.width*.5f);

        public float MaxReviewOffset()
        {
            float worst=0;
            for(int i=0;i<Route.steps.Length;i++)
                if(Route.steps[i].boxes>0)worst=Mathf.Max(worst,ReviewOffset(i));
            return worst;
        }

        void UpdateCenter()
        {
            bool visible=Stop.boxes>0 && !separated;
            centerPin.gameObject.SetActive(visible);
            if(!visible)return;
            var center=ReviewCenter(page);
            float high=order.vehicle.height*.001f+.16f-center.y;
            centerPin.localPosition=center+Vector3.up*(high*.5f);
            centerPin.localScale=new Vector3(.08f,high,.08f);
        }

        public void AimPallet(Ray ray)
        {
            if(inspection!=3)return;
            const float reach=3f;
            float closest=reach/load.lossyScale.x;
            hoveredPallet=-1;
            Vector3 end=ray.GetPoint(reach);
            var surface=new Plane(Vector3.up,Table);
            if(surface.Raycast(ray,out float floorDistance) && floorDistance<reach)
                end=ray.GetPoint(floorDistance);
            if(CanGrabPallet && !HasSwap)
            {
                var local=new Ray(load.InverseTransformPoint(ray.origin),load.InverseTransformDirection(ray.direction));
                for(int i=0;i<manifest.Count;i++)
                {
                    if(!Available(i))continue;
                    float top=palletTop[i];
                    var bounds=new Bounds(PalletPosition(i)+V(600,500,top*500),new Vector3(1.2f,top,1));
                    if(!bounds.IntersectRay(local,out float distance) || distance>=closest)continue;
                    hoveredPallet=i;closest=distance;
                }
                if(hoveredPallet>=0)
                {
                    pickFrame.localPosition=PalletPosition(hoveredPallet);
                    end=load.TransformPoint(local.GetPoint(closest));
                }
            }
            bool hit=hoveredPallet>=0;
            pickFrame.gameObject.SetActive(hit);
            palletPointer.startColor=palletPointer.endColor=hit?HitColor:AimColor;
            palletPointer.SetPosition(0,ray.origin);
            palletPointer.SetPosition(1,end);
            palletPointer.enabled=true;
            // Keep the cursor just in front of the hit surface, in world units.
            pointerTip.position=end-ray.direction*.005f;
            pointerTip.rotation=Quaternion.FromToRotation(Vector3.up,ray.direction);
            pointerTip.localScale=new Vector3(.013f,.002f,.013f)/preview.localScale.x;
            pointerTip.gameObject.SetActive(true);
        }

        public bool GrabPallet(Vector3 hand)
        {
            if(!CanGrabPallet || HasSwap || hoveredPallet<0 || !Available(hoveredPallet) || HoldingPallet)return false;
            heldPallet=hoveredPallet;
            dragPosition=PalletPosition(heldPallet);
            grabHand=load.InverseTransformPoint(hand);
            palletPointer.enabled=false;
            pointerTip.gameObject.SetActive(false);
            return true;
        }

        public void DragPallet(Vector3 hand)
        {
            var start=PalletPosition(heldPallet);
            var delta=load.InverseTransformPoint(hand)-grabHand;
            var proposed=start+new Vector3(delta.x,0,delta.z);
            dragPosition=new Vector3(start.x,.14f,Mathf.Clamp(proposed.z,0,(order.vehicle.width-1000)*.001f));
            int target=-1;
            for(int i=0;i<manifest.Count;i++)
            {
                if(!Available(i) || i==heldPallet || Mathf.Abs(manifest[i].dx-manifest[heldPallet].dx)>.001f)continue;
                var slot=PalletPosition(i);
                if(Mathf.Abs(proposed.z-slot.z)<=.40f && Mathf.Abs(proposed.x-slot.x)<=.55f)target=i;
            }
            if(target!=swapTarget && swapTarget>=0)previewTrays[swapTarget].localPosition=PalletPosition(swapTarget);
            swapTarget=target;
            previewTrays[heldPallet].localPosition=pickFrame.localPosition=dragPosition;
            if(swapTarget>=0)
            {
                dropFrame.localPosition=PalletPosition(swapTarget);
                previewTrays[swapTarget].localPosition=start;
            }
            dropFrame.gameObject.SetActive(swapTarget>=0);
            UpdateCenter();
        }

        public bool ReleasePallet()
        {
            bool swap=HoldingPallet && swapTarget>=0;
            int a=heldPallet,b=swapTarget;
            CancelPallet();
            if(swap){PreviewPair(a,b);UpdateCenter();}
            if(swap)Debug.Log($"DESK_SWAP_OK truck={Route.truck} offset={ReviewOffset(0):F3} worst={MaxReviewOffset():F3}");
            return swap;
        }

        public void CancelPallet()
        {
            heldPallet=swapTarget=hoveredPallet=-1;
            if(!pickFrame)return;
            pickFrame.gameObject.SetActive(false);
            dropFrame.gameObject.SetActive(false);
            palletPointer.enabled=false;
            pointerTip.gameObject.SetActive(false);
            UpdateCenter();
        }

        public string PalletReviewInfo()
        {
            if(!CanGrabPallet)return AuditInfo();
            string instruction=HoldingPallet?(swapTarget>=0?$"松开侧握交换 {manifest[heldPallet].pallet} / {manifest[swapTarget].pallet}":"移到同排另一托"):
                hoveredPallet>=0?$"{manifest[hoveredPallet].pallet}   {palletMass[hoveredPallet]/1000f:F2} kg   侧握抓取":"指向托盘  侧握抓取";
            return $"第 {Route.truck} 车   {instruction}\n横偏 {ReviewOffset(0):F1} mm   全程最大 {MaxReviewOffset():F1} mm";
        }
    }
}

using System;
using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalRunner
    {
        [Serializable] class Pair { public string first,second; }
        [Serializable] class Request { public Pair[] swaps; }
        [Serializable] class RevisionResult { public string id,parent; }
        bool sending,uncertain;
        string revisionNote;

        void Suggest()
        {
            revisionNote=view.SuggestSwap()?null:"没有能降低全程最大横偏的同排换位";
        }
        string SwapInfo() => $"{view.First} / {view.Second}   最大横偏 {view.Before:F1} → {view.MaxReviewOffset():F1} mm\n"+
            (sending?"正在保存":uncertain?"未收到回执    重试确认":xr?"A 应用换位    B 撤销":"回车应用换位    退格撤销");

        void Decide(bool commit)
        {
            if(fault!=null || sending || !view.HasSwap || (!commit && uncertain))return;
            revisionNote=null;
            if(!commit){view.EndSwap(false);return;}
            if(offline!=null){CommitSwap();return;}
            StartCoroutine(SaveSwap());
        }
        void CommitSwap()
        {
            view.EndSwap(true);
            uncertain=false;revisionNote="已应用    后续按新托位装车";Pulse(.3f);
            Debug.Log("DESK_COMMIT_OK");
        }
        IEnumerator SaveSwap()
        {
            sending=true;
            var data=new Request{swaps=new[]{new Pair{first=view.First,second=view.Second}}};
            using(var req=new UnityWebRequest(url.Substring(0,url.Length-7)+"/revisions","POST"))
            {
                req.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(data)));
                req.downloadHandler=new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type","application/json");
                req.timeout=25;
                yield return req.SendWebRequest();
                sending=false;
                if(req.responseCode>=400 && req.responseCode<500 && req.responseCode!=408 && req.responseCode!=429)
                {
                    fault="计划已变化    请退出后重读订单";running=false;yield break;
                }
                uncertain=true;
                if(req.result!=UnityWebRequest.Result.Success)yield break;
                var response=JsonUtility.FromJson<RevisionResult>(req.downloadHandler.text);
                if(response==null || response.parent!=key || string.IsNullOrEmpty(response.id) ||
                    !Regex.IsMatch(response.id,"^[a-f0-9]{64}$"))yield break;
                url=url.Replace("/"+key+"/","/"+response.id+"/");
                key=response.id;
                CommitSwap();
            }
        }
    }
}

using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace ZhiZai.Robotics
{
    public sealed partial class DirectLoad
    {
        [Serializable] class Placement
        {
            public string code;
            public int slot,bottom,length,width,height,grams,limit,stop;
        }
        [Serializable] class Receipt
        {
            public int truck,scenario;
            public Placement[] items;
        }
        public string Report()
        {
            var data=new Receipt{truck=truck,scenario=scenario,items=new Placement[Count]};
            for(int i=0;i<Count;i++)
            {
                var a=boxes[i];
                data.items[i]=new Placement{code=a.code,slot=seats[i],bottom=Mathf.RoundToInt(placed[i].min.y*1000),
                    length=a.FeedLength,width=a.FeedWidth,height=a.height,grams=a.grams,limit=a.limit,stop=stops[a.code]};
            }
            return JsonUtility.ToJson(data);
        }
    }
    public sealed partial class PortalRunner
    {
        DirectLoad submitted;
        string reportNote;
        IEnumerator UploadTrial(DirectLoad sim)
        {
            submitted=sim;reportNote="正在复核";
            var payload=Encoding.UTF8.GetBytes(sim.Report());
            for(int attempt=0;attempt<3;attempt++)
            using(var req=new UnityWebRequest(url.Substring(0,url.Length-7)+"/direct","POST"))
            {
                req.uploadHandler=new UploadHandlerRaw(payload);
                req.downloadHandler=new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type","application/json");
                req.timeout=15;
                yield return req.SendWebRequest();
                if(sim!=direct)yield break;
                if(req.result==UnityWebRequest.Result.Success)
                {
                    reportNote="直装结果已复核";Debug.Log("DIRECT_REPORT "+req.downloadHandler.text);
                    yield break;
                }
                if(attempt<2 && (req.result==UnityWebRequest.Result.ConnectionError || req.responseCode>=500))
                {
                    reportNote="连接中断  保留结果并重试";
                    yield return new WaitForSecondsRealtime(2<<attempt);
                    if(sim!=direct)yield break;
                }
                else
                {
                    reportNote="复核失败  按 A 或空格重试";
                    submitted=null;yield break;
                }
            }
        }
    }
}

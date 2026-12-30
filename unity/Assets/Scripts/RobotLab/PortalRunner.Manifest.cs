using UnityEngine;

namespace ZhiZai.Robotics
{
    public sealed partial class PortalRunner
    {
        readonly string[] fields={"箱号","长 mm","宽 mm","高 mm","质量 g","承压 g","站点"};
        string[] values;
        bool insert;
        string editError;
        void Manifest(bool add)
        {
            trialRunning=false;editing=true;insert=add;editError=null;
            values=new string[fields.Length];
            if(add){for(int i=0;i<values.Length;i++)values[i]=string.Empty;return;}
            var a=direct.Current;
            values=new[]{a.code,a.FeedLength.ToString(),a.FeedWidth.ToString(),a.height.ToString(),
                a.grams.ToString(),a.limit.ToString(),direct.Stop.ToString()};
        }
        void DrawManifest(GUIStyle text,GUIStyle button)
        {
            GUI.color=new Color(.04f,.11f,.19f,.98f);
            GUI.DrawTexture(new Rect(16,194,338,368),Texture2D.whiteTexture);
            GUI.color=Color.white;
            GUILayout.BeginArea(new Rect(30,205,309,346));
            GUILayout.Label(insert?"插入允许真空抓取的箱子":"修正待抓箱  按供料朝向填写",text);
            for(int i=0;i<fields.Length;i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(fields[i],text,GUILayout.Width(92));
                if(i==0 && !insert)GUILayout.Label(values[i],text);
                else values[i]=GUILayout.TextField(values[i],i==0?32:9,GUILayout.Height(27));
                GUILayout.EndHorizontal();
            }
            GUILayout.Label(editError==null?"仅修改本次直装仿真":editError,text);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("重新配载",button,GUILayout.Height(32)))
            {
                if(int.TryParse(values[1],out int l) && int.TryParse(values[2],out int w) &&
                    int.TryParse(values[3],out int h) && int.TryParse(values[4],out int grams) &&
                    int.TryParse(values[5],out int limit) && int.TryParse(values[6],out int stop) &&
                    direct.Revise(new PortalOrder.Item{code=values[0].Trim(),length=l,width=w,height=h,grams=grams,
                        limit=limit,vacuum=true},stop,insert))
                {
                    submitted=null;reportNote=null;
                    editing=false;Feedback(true,"已重算未装货物");
                }
                else editError="检查箱号、规格、质量和站点";
            }
            if(GUILayout.Button("取消",button,GUILayout.Height(32)))editing=false;
            GUILayout.EndHorizontal();GUILayout.EndArea();
        }
    }
}

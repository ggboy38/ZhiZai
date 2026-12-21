using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace ZhiZai.Robotics
{
    public sealed partial class RobotLab
    {
        void StartAuto() {message="SELECT TEACH";}
        void AutoStep() {sim.Pause();}

        IEnumerator Smoke()
        {
            RobotTest.Basics();
            RobotTest.Teach(sim);
            var clip=Archive.Read(File.ReadAllText(last));
            yield return Sync(true);
            if(!uploaded) {Application.Quit(3);yield break;}
            RobotTest.VerifyClip(sim,clip);
            yield return Sync(true);
            if(!uploaded) {Application.Quit(4);yield break;}
            sim.Reset();message="DESKTOP CHECK";Draw();
            if(!string.IsNullOrEmpty(shot))
            {
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(shot);
                for(int i=0;i<120 && !File.Exists(shot);i++) yield return null;
            }
            Debug.Log("ROBOT_HTTP_OK "+clip.result.ticks+" ticks "+clip.result.path_m+" m");
            Application.Quit(0);
        }
    }
}

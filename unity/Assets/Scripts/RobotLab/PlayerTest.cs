using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace ZhiZai.Robotics
{
    public sealed partial class RobotLab
    {
        IEnumerator Smoke()
        {
            RobotTest.Basics();
            if(sim.cell.stacked)
            {
                StartAuto();
                while(sim.running) {AutoStep();Draw();}
                RobotTest.Expect(sim.phase==Phase.Success,"stack auto "+sim.status);
                var batchClip=Archive.Read(Path.Combine(Archive.Root,sim.clip.result.id+".json"));
                yield return Sync(true);
                if(!uploaded) {Application.Quit(8);yield break;}
                RobotTest.VerifyClip(sim,batchClip);
                yield return Sync(true);
                if(!uploaded) {Application.Quit(9);yield break;}
                angle=-33;elev=19;
                Draw();
                yield return Capture();
                Debug.Log("ROBOT_HTTP_OK STACK "+sim.cell.index+" "+sim.ticks);
                Application.Quit(0);yield break;
            }
            RobotTest.Teach(sim);
            var clip=Archive.Read(Path.Combine(Archive.Root,sim.clip.result.id+".json"));
            yield return Sync(true);
            if(!uploaded) {Application.Quit(3);yield break;}
            RobotTest.VerifyClip(sim,clip);
            yield return Sync(true);
            if(!uploaded) {Application.Quit(4);yield break;}
            Switch("guard");
            RobotTest.Obstacle(sim);
            yield return Sync(true);
            if(!uploaded) {Application.Quit(5);yield break;}
            var assisted=Archive.Read(Path.Combine(Archive.Root,sim.clip.result.id+".json"));
            RobotTest.VerifyClip(sim,assisted);
            yield return Sync(true);
            if(!uploaded) {Application.Quit(6);yield break;}
            Switch("plain");
            StartAuto();
            while(sim.running) AutoStep();
            RobotTest.Expect(sim.phase==Phase.Success,"auto");
            yield return Sync(true);
            if(!uploaded) {Application.Quit(7);yield break;}
            Switch("guard");
            StartAuto();
            while(sim.running) { AutoStep(); Draw(); }
            follow=Array.IndexOf(Environment.GetCommandLineArgs(),"-tool-view")>=0;
            if(follow) { angle=35; elev=20; }
            Draw();
            yield return Capture();
            Debug.Log("ROBOT_HTTP_OK "+clip.result.ticks+" ticks "+clip.result.path_m+" m");
            Application.Quit(0);
        }

        IEnumerator Capture()
        {
            if(!string.IsNullOrEmpty(shot))
            {
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(shot);
                for(int i=0;i<120 && !File.Exists(shot);i++) yield return null;
            }
        }
    }
}

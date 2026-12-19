using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace ZhiZai
{
    public sealed class Rig : MonoBehaviour
    {
        private readonly Vector3 focus = new Vector3(0, 1.43f, 2.48f);
        private Camera cameraView;
        private Workbench bench;
        private LineRenderer pointer;
        private float yaw = -25, pitch = 24, distance = 3.12f;
        private bool pressed;
        private readonly List<XRInputSubsystem> subsystems = new List<XRInputSubsystem>();
        private XRInputSubsystem tracking;
        public bool IsHeadset => Application.platform == RuntimePlatform.Android;

        public void Bind(Workbench workbench)
        {
            bench = workbench;
            cameraView = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener))
                .GetComponent<Camera>();
            cameraView.tag = "MainCamera";
            cameraView.backgroundColor = new Color(.043f,.079f,.12f);
            cameraView.clearFlags = CameraClearFlags.SolidColor;
            cameraView.nearClipPlane = .04f;
            cameraView.farClipPlane = 40f;
            float fitVertical = Mathf.Atan(Mathf.Tan(52f * Mathf.Deg2Rad / 2f) *
                (16f / 9f) / cameraView.aspect) * Mathf.Rad2Deg * 2f;
            cameraView.fieldOfView = Mathf.Max(48f, fitVertical);
            cameraView.transform.SetParent(transform, false);
            pointer = new GameObject("Controller pointer", typeof(LineRenderer)).GetComponent<LineRenderer>();
            pointer.transform.SetParent(transform, false);
            pointer.sharedMaterial = Resources.Load<Material>("Pointer");
            pointer.startColor = pointer.endColor = new Color(.28f, .98f, .79f);
            pointer.startWidth = .009f;
            pointer.endWidth = .003f;
            pointer.positionCount = 2;
            pointer.enabled = false;
            Orbit();
        }

        private void Update()
        {
            if (IsHeadset) UpdateXR();
            else UpdateDesktop();
        }

        private void Orbit()
        {
            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0);
            cameraView.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * distance,
                rotation);
        }

        private void UpdateDesktop()
        {
            bool typing = GUI.GetNameOfFocusedControl() == "Endpoint" ||
                GUI.GetNameOfFocusedControl() == "PlanKey";
            if (!typing)
            {
                if (Input.GetKeyDown(KeyCode.LeftArrow)) bench.Move(-1);
                if (Input.GetKeyDown(KeyCode.RightArrow)) bench.Move(1);
                if (Input.GetKeyDown(KeyCode.N)) bench.GoToStop();
                if (Input.GetKeyDown(KeyCode.R)) bench.Move(-10000);
            }
            if (Input.GetMouseButton(1))
            {
                yaw += Input.GetAxis("Mouse X") * 4f;
                pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 4f, 3f, 75f);
            }
            distance = Mathf.Clamp(distance - Input.mouseScrollDelta.y * .19f, 1.45f, 6f);
            Orbit();
            Vector3 mouse = Input.mousePosition;
            bool insideEditor = mouse.x < 550 && Screen.height - mouse.y < 176;
            if (Input.GetMouseButtonDown(0) && !insideEditor)
                Click(cameraView.ScreenPointToRay(mouse));
        }

        private void UpdateXR()
        {
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            InputDevice hand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (tracking == null || !tracking.running)
            {
                SubsystemManager.GetInstances(subsystems);
                tracking = subsystems.Find(device => device.running);
            }
            bool floor = tracking != null &&
                (tracking.GetTrackingOriginMode() & TrackingOriginModeFlags.Floor) != 0;
            Vector3 origin = floor ? Vector3.zero : Vector3.up * 1.55f;
            if (Pose(head, out var headPos, out var headRot))
                cameraView.transform.SetPositionAndRotation(origin + headPos, headRot);
            if (!Pose(hand, out var pos, out var rot))
            {
                pointer.enabled = false;
                pressed = false;
                return;
            }
            var ray = new Ray(origin + pos, rot * Vector3.forward);
            pointer.enabled = true;
            pointer.SetPosition(0, ray.origin);
            bool hit = Physics.Raycast(ray, out var result, 8f);
            pointer.SetPosition(1, hit ? result.point : ray.GetPoint(5f));
            hand.TryGetFeatureValue(CommonUsages.triggerButton, out bool trigger);
            if (trigger && !pressed && hit && result.collider.TryGetComponent<WorldButton>(out var button))
                button.Action();
            pressed = trigger;
        }

        private static bool Pose(InputDevice device, out Vector3 pos, out Quaternion rot)
        {
            bool havePosition = device.TryGetFeatureValue(CommonUsages.devicePosition, out pos);
            bool haveRotation = device.TryGetFeatureValue(CommonUsages.deviceRotation, out rot);
            return havePosition && haveRotation;
        }

        private static void Click(Ray ray)
        {
            if (Physics.Raycast(ray, out var hit, 12f) &&
                hit.collider.TryGetComponent<WorldButton>(out var button))
                button.Action();
        }
    }
}

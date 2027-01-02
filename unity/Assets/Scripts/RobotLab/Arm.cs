using UnityEngine;

namespace ZhiZai.Robotics
{
    // Position in metres, radians in base-to-tool order. A spherical wrist
    // permits a closed form solution, with no per-frame iteration budget.
    public static class Arm
    {
        public const float Dt = 1f / 30, Rate = 2.5f;
        public static readonly Vector3[] Axis = {
            Vector3.up, Vector3.left, Vector3.left, Vector3.left, Vector3.up, Vector3.forward
        };
        public static readonly Vector3[] Link = {
            Vector3.up*.23f, Vector3.forward*.43f, Vector3.forward*.40f,
            Vector3.zero, Vector3.zero, Vector3.down*.12f
        };
        public static readonly float[] Min = {-1.52f,-.5f,-2.72f,-2.9f,-1.48f,-3.05f};
        public static readonly float[] Max = {1.52f,2.1f,-.15f,2.9f,1.48f,3.05f};
        public static Quaternion Turn(int i, float angle) =>
            Quaternion.AngleAxis(angle * Mathf.Rad2Deg, Axis[i]);

        public static Pose FK(float[] q, Vector3[] points = null)
        {
            Pose p = Pose.identity;
            for (int i=0; i<6; i++)
            {
                p.rotation *= Turn(i,q[i]);
                p.position += p.rotation * Link[i];
                if (points != null) points[i] = p.position;
            }
            return p;
        }

        public static bool Legal(float[] q)
        {
            if (q == null || q.Length != 6) return false;
            for (int i=0; i<6; i++)
                if (!(q[i]>=Min[i] && q[i]<=Max[i])) return false;
            return true;
        }

        public static string Solve(Pose goal, out float[] q)
        {
            q = new float[6];
            var r = goal.rotation;
            if (!(Mathf.Abs(Quaternion.Dot(r,r)-1)<.001f)) return "BAD_ROTATION";
            Vector3 d = goal.position - r * Link[5] - Link[0];
            float radial = Mathf.Sqrt(d.x*d.x+d.z*d.z);
            float a=Link[1].z, b=Link[2].z;
            float c = (d.sqrMagnitude-a*a-b*b)/(2*a*b);
            if (!(Mathf.Abs(c)<=1)) return "UNREACHABLE_TARGET";
            if (radial < .005f) return "SINGULAR_BASE";
            q[0]=Mathf.Atan2(d.x,d.z);
            q[2]=-Mathf.Acos(c);
            q[1]=Mathf.Atan2(d.y,radial)-Mathf.Atan2(b*Mathf.Sin(q[2]),a+b*c);
            var wrist = Quaternion.Inverse(Turn(0,q[0])*Turn(1,q[1]+q[2])) * r;
            // Decompose Rx(-pitch) Ry(yaw) Rz(roll).
            var f = wrist * Vector3.forward;
            if (Mathf.Abs(f.x)>.99999f) return "SINGULAR_WRIST";
            q[3]=Mathf.Atan2(f.y,f.z);
            q[4]=Mathf.Asin(f.x);
            q[5]=Mathf.Atan2(-(wrist*Vector3.up).x,(wrist*Vector3.right).x);
            if (!Legal(q)) return "JOINT_LIMIT";
            var actual=FK(q);
            return Vector3.Distance(actual.position,goal.position)<.0001f &&
                Quaternion.Angle(actual.rotation,r)<.1f ? null : "IK_RESIDUAL";
        }
    }

    public sealed class Clutch
    {
        bool active;
        Pose handStart, toolStart, filtered;
        public void Release() => active=false;
        public Pose Map(Pose hand, Pose current, float gain=1)
        {
            if (!active)
            {
                active=true; handStart=hand; toolStart=filtered=current;
                return current;
            }
            var delta=hand.rotation*Quaternion.Inverse(handStart.rotation);
            filtered.position=Vector3.Lerp(filtered.position,
                toolStart.position+(hand.position-handStart.position)*gain,.42f);
            filtered.rotation=Quaternion.Slerp(filtered.rotation,Quaternion.Slerp(Quaternion.identity,delta,gain)*toolStart.rotation,.42f);
            return filtered;
        }
    }
}

using System;

namespace SnowballChaos.Motion
{
    [Serializable]
    public class JointPoint
    {
        public float x;
        public float y;
        public float conf;

        public bool IsValid(float minConf = 0.15f) => conf >= minConf;
    }

    [Serializable]
    public class JointsData
    {
        public JointPoint nose = new JointPoint();
        public JointPoint left_eye = new JointPoint();
        public JointPoint right_eye = new JointPoint();
        public JointPoint left_ear = new JointPoint();
        public JointPoint right_ear = new JointPoint();
        public JointPoint left_shoulder = new JointPoint();
        public JointPoint right_shoulder = new JointPoint();
        public JointPoint left_elbow = new JointPoint();
        public JointPoint right_elbow = new JointPoint();
        public JointPoint left_wrist = new JointPoint();
        public JointPoint right_wrist = new JointPoint();
        public JointPoint left_hip = new JointPoint();
        public JointPoint right_hip = new JointPoint();
        public JointPoint left_knee = new JointPoint();
        public JointPoint right_knee = new JointPoint();
        public JointPoint left_ankle = new JointPoint();
        public JointPoint right_ankle = new JointPoint();
    }

    [Serializable]
    public class ActionsData
    {
        public int jump_count;
        public bool jump_event;
        public bool is_airborne;
        public bool is_squatting;
        public bool left_slash;
        public bool right_slash;
        public float left_speed;
        public float right_speed;
        public float left_dir_x;
        public float left_dir_y;
        public float right_dir_x;
        public float right_dir_y;
    }

    [Serializable]
    public class PosePacket
    {
        public int seq;
        public double ts;
        public float fps;
        public float infer_ms;
        public float total_ms;
        public bool mirror;
        public bool detected;
        public int frame_w;
        public int frame_h;
        public JointsData joints = new JointsData();
        public ActionsData actions = new ActionsData();
    }

    [Serializable]
    public class StreamEventPacket
    {
        // "snowball", "gift", "coal", "blizzard"
        public string type = "snowball";
        public string sender = "Viewer";
        public int count = 1;
        public string platform = "local";
    }
}

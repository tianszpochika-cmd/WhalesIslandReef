namespace UnityEngine
{
    public static class Application
    {
        public static string persistentDataPath => throw new System.Exception("no player files");
    }
    public static class JsonUtility
    {
        public static string ToJson(object request) => throw new System.Exception("replay forbids live transport");
    }
}

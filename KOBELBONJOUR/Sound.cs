namespace KOBELBONJOUR
{
    public class Sound
    {
        private readonly string name;
        private readonly string path;

        public Sound(string name, string path)
        {
            this.name = name;
            this.path = path;
        }

        public string GetName() => name;
        public string GetPath() => path;
    }
}

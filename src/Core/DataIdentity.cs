namespace FleshSqueeze.Core
{
    public static class DataIdentity
    {
        // This historical key is shared by both hosts so existing KKS cards remain readable.
        public const string ExtendedDataId = "fleshsqueeze.kks";
#if KK
        public const string Platform = "KK";
        public const string Preview = "27";
#else
        public const string Platform = "KKS";
        public const string Preview = "27";
#endif
    }
}

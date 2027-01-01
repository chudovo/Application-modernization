namespace Warehouse.Contracts
{
    /// <summary>
    /// Who is sitting at the client. The client sets it once after sign-in; no method of IWarehouse has a parameter for it.
    /// On .NET Framework the value lives in the logical call context, which .NET Remoting sends along with every call.
    /// </summary>
    public static class CurrentUser
    {
        public const string Key = "warehouse-user";

#if NET48
        public static string Name
        {
            get { return System.Runtime.Remoting.Messaging.CallContext.LogicalGetData(Key) as string; }
            set { System.Runtime.Remoting.Messaging.CallContext.LogicalSetData(Key, value); }
        }
#else
        private static readonly System.Threading.AsyncLocal<string> name = new System.Threading.AsyncLocal<string>();

        public static string Name
        {
            get { return name.Value; }
            set { name.Value = value; }
        }
#endif
    }
}

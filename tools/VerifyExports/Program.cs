using System;
using DCAutomate.Lib;

namespace DCAutomate.Tools
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            return VerifyExports.Run(args, Console.Out, Console.Error);
        }
    }
}

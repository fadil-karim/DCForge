using System;
using DCAccelerate.Lib;

namespace DCAccelerate.Tools
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            return VerifyExports.Run(args, Console.Out, Console.Error);
        }
    }
}

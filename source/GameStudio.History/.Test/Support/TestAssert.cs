using System;
using System.IO;
using System.Linq;

namespace GameStudio.History.Test
{
    internal static class TestAssert
    {
        internal static int Count { get; private set; }

        internal static void True(bool value, string message)
        {
            Count++;

            if (value == false)
                throw new Exception(message);
        }

        internal static void Bytes(byte[] expected, byte[] actual)
            => True(expected.SequenceEqual(actual), "Bytes differ.");

        internal static void Reject(Action action)
        {
            Count++;

            try
            {
                action();
            }
            catch (Exception error) when (error is InvalidDataException || error is ArgumentException
                || error is IOException || error is System.Xml.XmlException || error is FormatException
                || error is InvalidOperationException || error is UnauthorizedAccessException)
            {
                return;
            }

            throw new Exception("Expected rejection.");
        }
    }
}

using System;
using System.Threading.Tasks;

namespace GameStudio.Engine
{
    /// <summary>Holds workspace admission until the operation releases it.</summary>
    public interface IWorkspaceLease : IDisposable
    {
        Task Completion { get; }
    }
}

namespace AsynCUDA13.Shared.Interfaces;

public interface ICudaRuntimeService : IRuntimeService
{
    int ThreadsActive { get; }
    int ThreadsIdle { get; }
}

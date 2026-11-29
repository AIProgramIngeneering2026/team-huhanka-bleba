using GrafanaReports.Domain.Enums;

namespace GrafanaReports.Domain.Entities;

public class JobStrategy
{
    public (State ExecutingState, string ExecutingOperationName)[] Stages { get; init; } = [];

    public (State ExecutingState, string ExecutingOperationName) GetStageByOperationName(string operationName) =>
        Stages.First(x => x.ExecutingOperationName == operationName);

    public (State ExecutingState, string ExecutingOperationName) GetStageAfterOperationName(string operationName)
    {
        var index = Array.IndexOf(Stages, GetStageByOperationName(operationName)) + 1;
        return index < Stages.Length ? Stages[index] : throw new ArgumentOutOfRangeException();
    }
}
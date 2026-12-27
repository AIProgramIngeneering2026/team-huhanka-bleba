namespace GrafanaReports.Domain.Exceptions;

/// <summary>
/// Ошибка сценария «агент предлагает — оператор решает» с машинным кодом отказа.
/// Коды и соответствующие им HTTP-статусы маппит JobAnalysisController:
///   job_not_found (404), job_not_completed (409), agent_timeout (504),
///   agent_error / invalid_agent_response (502), suggestion_not_found (404),
///   invalid_comment (400), decision_conflict (409).
/// Сообщение не содержит секретов и данных пользовательских документов.
/// </summary>
public class JobAnalysisException : Exception
{
    public string ErrorCode { get; }

    public JobAnalysisException(string errorCode, string message) : base(message)
    {
        ErrorCode = errorCode;
    }
}
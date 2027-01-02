namespace GSE.Daedalus.Analysis;

[Flags]
public enum DaedalusQuestDetectionReason
{
    None = 0,
    MisPrefix = 1 << 0,          // Explizites MIS_-Präfix
    KnownStoryPrefix = 1 << 1,   // Bekannte Story-/Kapitel-Variablen (KAPITEL, CHAPTER, QUEST_, ...)
    LogTopicCoupling = 1 << 2,   // Gelesen/Geschrieben in Funktion mit Log_CreateTopic / Log_SetTopicStatus / B_LogEntry / Log_AddEntry
    DialogStateCoupling = 1 << 3 // In C_INFO.Condition gelesen UND in C_INFO.Information / Info_AddChoice geschrieben
}

public sealed record DaedalusDetectedQuestVariable(
    string VariableName,
    DaedalusQuestDetectionReason Reasons,
    string? LinkedTopicKey = null);

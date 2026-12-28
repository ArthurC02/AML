namespace Aml.Core.Cases;

public enum CaseStep { ReadNews, LookUpJudgments, SearchWeb, Decided, LeftToReviewer }

public enum ProgressState { Running, Finished }

public enum CaseSource { AdverseNews, Judgments, WebSearch }

public enum SourceGap { SourceNotConfigured, EarlierSourceFailed }

public enum CaseStatus { Open, InReview, Closed }

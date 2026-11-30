namespace LoanTrail.Domain;

public static class LoanApplication
{
    public const decimal MinAmount = 10_000m;
    public const decimal MaxAmount = 2_000_000m;
    public const int MinTermMonths = 3;
    public const int MaxTermMonths = 36;

    public static LoanState Fold(IEnumerable<LoanEvent> events) => events.Aggregate(LoanState.Initial, Evolve);

    public static IReadOnlyList<LoanEvent> Decide(LoanCommand command, LoanState state) => command switch
    {
        StartApplication start => Start(start, state),
        AttachDocument attach => Attach(attach, state),
        SubmitApplication => Submit(state),
        WithdrawApplication withdraw => Withdraw(withdraw, state),
        RecordCreditScore record => RecordScore(record, state),
        ApproveApplication approve => Approve(approve, state),
        RejectApplication reject => Reject(reject, state),
        ErasePersonalData => Erase(state),
        _ => throw new ArgumentOutOfRangeException(nameof(command), command.GetType().Name, "Unknown command."),
    };

    public static LoanState Evolve(LoanState state, LoanEvent @event) => @event switch
    {
        ApplicationStarted started => state with
        {
            Id = started.ApplicationId,
            Status = ApplicationStatus.Draft,
            Applicant = started.Applicant,
            Amount = started.Amount,
            TermMonths = started.TermMonths,
        },
        DocumentAttached attached => state with { Documents = state.Documents.SetItem(attached.Type, attached.FileName) },
        ApplicationSubmitted => state with { Status = ApplicationStatus.Submitted },
        ApplicationWithdrawn => state with { Status = ApplicationStatus.Withdrawn },
        CreditScoreRecorded recorded => state with { CreditScore = recorded.Score },
        ApplicationReferred referred => state with
        {
            Status = ApplicationStatus.InReview,
            ReferralReason = referred.Reason,
        },
        ApplicationApproved approved => state with
        {
            Status = ApplicationStatus.Approved,
            Decision = new LoanDecision(
                approved.DecidedBy, approved.ApprovedAmount, approved.MonthlyRate, approved.MonthlyInstallment, null),
        },
        ApplicationRejected rejected => state with
        {
            Status = ApplicationStatus.Rejected,
            Decision = new LoanDecision(rejected.DecidedBy, null, null, null, rejected.Reason),
        },
        PersonalDataErased => state with { Applicant = null, PersonalDataErased = true },
        _ => throw new ArgumentOutOfRangeException(nameof(@event), @event.GetType().Name, "Unknown event."),
    };

    private static LoanEvent[] Start(StartApplication command, LoanState state)
    {
        if (state.Status != ApplicationStatus.NotStarted)
        {
            throw new RuleViolationException("ALREADY_STARTED", "The application has already been started.");
        }

        Validate(command.Applicant);
        if (command.Amount is < MinAmount or > MaxAmount || decimal.Round(command.Amount, 2) != command.Amount)
        {
            throw new InvalidInputException(
                "AMOUNT_OUT_OF_RANGE", $"The amount must be between {MinAmount} and {MaxAmount} TRY with at most two decimals.");
        }

        if (command.TermMonths is < MinTermMonths or > MaxTermMonths)
        {
            throw new InvalidInputException(
                "TERM_OUT_OF_RANGE", $"The term must be between {MinTermMonths} and {MaxTermMonths} months.");
        }

        return [new ApplicationStarted(command.ApplicationId, command.Applicant, command.Amount, command.TermMonths)];
    }

    private static void Validate(Applicant applicant)
    {
        if (string.IsNullOrWhiteSpace(applicant.FirstName) || applicant.FirstName.Length > 100
            || string.IsNullOrWhiteSpace(applicant.LastName) || applicant.LastName.Length > 100)
        {
            throw new InvalidInputException(
                "INVALID_NAME", "The first name and the last name are required and at most 100 characters each.");
        }

        if (!NationalId.IsValid(applicant.NationalId))
        {
            throw new InvalidInputException("INVALID_NATIONAL_ID", "The national identity number is not valid.");
        }

        if (!applicant.Email.Contains('@') || applicant.Email.Length > 254)
        {
            throw new InvalidInputException("INVALID_EMAIL", "The e-mail address is not valid.");
        }

        if (applicant.MonthlyIncome <= 0)
        {
            throw new InvalidInputException("INVALID_INCOME", "The monthly income must be greater than zero.");
        }
    }

    private static LoanEvent[] Attach(AttachDocument command, LoanState state)
    {
        if (!state.IsOpen)
        {
            throw InvalidState(state, "attach a document");
        }

        if (string.IsNullOrWhiteSpace(command.FileName) || command.FileName.Length > 255)
        {
            throw new InvalidInputException("INVALID_FILE_NAME", "The file name is required and must be at most 255 characters.");
        }

        return [new DocumentAttached(command.Type, command.FileName)];
    }

    private static LoanEvent[] Submit(LoanState state)
    {
        if (state.Status != ApplicationStatus.Draft)
        {
            throw InvalidState(state, "submit");
        }

        var missing = Enum.GetValues<DocumentType>().Where(type => !state.Documents.ContainsKey(type)).ToList();
        if (missing.Count > 0)
        {
            throw new RuleViolationException(
                "MISSING_DOCUMENTS", $"These documents are missing: {string.Join(", ", missing)}.");
        }

        return [new ApplicationSubmitted()];
    }

    private static LoanEvent[] Withdraw(WithdrawApplication command, LoanState state)
    {
        if (!state.IsOpen)
        {
            throw InvalidState(state, "withdraw");
        }

        if (command.Reason is { Length: > 500 })
        {
            throw new InvalidInputException("INVALID_REASON", "The reason must be at most 500 characters.");
        }

        return [new ApplicationWithdrawn(command.Reason)];
    }

    private static LoanEvent[] RecordScore(RecordCreditScore command, LoanState state)
    {
        if (state.Status != ApplicationStatus.Submitted)
        {
            throw InvalidState(state, "record a credit score for");
        }

        if (command.Score is < CreditPolicy.MinScore or > CreditPolicy.MaxScore)
        {
            throw new InvalidInputException(
                "INVALID_SCORE", $"A credit score is between {CreditPolicy.MinScore} and {CreditPolicy.MaxScore}.");
        }

        var outcome = CreditPolicy.Evaluate(command.Score, state.Amount, state.TermMonths, state.Applicant!.MonthlyIncome);
        return [new CreditScoreRecorded(command.Score), outcome];
    }

    private static LoanEvent[] Approve(ApproveApplication command, LoanState state)
    {
        Underwriter.Validate(command.UnderwriterId);
        if (state.Status != ApplicationStatus.InReview)
        {
            throw InvalidState(state, "approve");
        }

        var approvedAmount = command.ApprovedAmount ?? state.Amount;
        if (approvedAmount < MinAmount || decimal.Round(approvedAmount, 2) != approvedAmount)
        {
            throw new InvalidInputException(
                "AMOUNT_OUT_OF_RANGE", $"The approved amount must be at least {MinAmount} TRY with at most two decimals.");
        }

        if (approvedAmount > state.Amount)
        {
            throw new RuleViolationException(
                "AMOUNT_ABOVE_REQUEST", $"The approved amount cannot be more than the {state.Amount} TRY asked for.");
        }

        var installment = CreditPolicy.MonthlyInstallment(approvedAmount, state.TermMonths);
        if (installment / state.Applicant!.MonthlyIncome > CreditPolicy.MaxIncomeShare)
        {
            throw new RuleViolationException(
                "INSTALLMENT_TOO_HIGH", $"The monthly installment of {installment} TRY is more than half of the income.");
        }

        return [new ApplicationApproved(
            approvedAmount, CreditPolicy.MonthlyRate, installment, Underwriter.Name(command.UnderwriterId))];
    }

    private static LoanEvent[] Reject(RejectApplication command, LoanState state)
    {
        Underwriter.Validate(command.UnderwriterId);
        if (state.Status != ApplicationStatus.InReview)
        {
            throw InvalidState(state, "reject");
        }

        if (string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Length > 500)
        {
            throw new InvalidInputException(
                "INVALID_REASON", "A rejection needs a reason of at most 500 characters.");
        }

        return [new ApplicationRejected(command.Reason, Underwriter.Name(command.UnderwriterId))];
    }

    private static LoanEvent[] Erase(LoanState state)
    {
        if (state.IsOpen)
        {
            throw new RuleViolationException(
                "APPLICATION_OPEN", "Personal data can only be erased once the application is decided or withdrawn.");
        }

        return state.PersonalDataErased ? [] : [new PersonalDataErased()];
    }

    private static RuleViolationException InvalidState(LoanState state, string action) =>
        new("INVALID_STATE", $"Cannot {action} an application that is {state.Status}.");
}

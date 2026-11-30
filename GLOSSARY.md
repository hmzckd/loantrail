# LoanTrail

A consumer loan application desk: people apply for a loan, the system checks their credit score, and an underwriter
decides the cases the rules cannot decide alone.

## People

**Applicant**:
The person who asks for a loan through a **Loan Application**.
_Avoid_: Customer, user, borrower (they only become a borrower after the loan is paid out, which is out of scope)

**Underwriter**:
A bank employee who decides a **Loan Application** that was **Referred** to them.
_Avoid_: Analyst, reviewer, admin

## Applications

**Loan Application**:
One request by an **Applicant** for a given amount over a given term. It is the only thing whose history LoanTrail keeps.
_Avoid_: Loan (no money is lent here), request, case

**Draft**:
A **Loan Application** that has been started but not yet **Submitted**. Documents can still be added.

**Submitted**:
The **Applicant** has sent the **Loan Application** for a decision. Both required **Documents** are attached.

**Document**:
A file the **Applicant** attaches to a **Loan Application**: an identity document or an income proof. LoanTrail keeps
only its type and file name.

**Withdrawal**:
The **Applicant** cancels a **Loan Application** before a **Decision** is made.
_Avoid_: Cancellation

## Decisions

**Credit Score**:
A number from 1 to 1900 given by the **Credit Bureau** for an **Applicant**. Higher means less risk.

**Credit Bureau**:
The outside organisation that returns a **Credit Score** for a national identity number.

**Referral**:
The rules could not decide alone, so the **Loan Application** goes to an **Underwriter**.
_Avoid_: Escalation, manual queue

**Decision**:
The final answer to a **Loan Application**: approved or rejected, made either automatically or by an **Underwriter**.

**Approved Amount**:
The amount the bank agrees to lend. It is never more than the amount asked for, and an **Underwriter** may lower it.

**Monthly Installment**:
The fixed amount the **Applicant** would pay every month for the **Approved Amount** over the term.
_Avoid_: Payment

## Privacy

**Personal Data**:
What identifies an **Applicant**: name, national identity number, e-mail address and monthly income. LoanTrail
stores it only encrypted, with one key per **Loan Application**.

**Erasure Request**:
An **Applicant** asks, under KVKK, for their **Personal Data** to be erased. It applies to all their finished
**Loan Applications** at once; their **Decisions** stay.
_Avoid_: Deletion (nothing is deleted from the history, the key is)

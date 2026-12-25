----------------------------- MODULE SearchRuns -----------------------------
(* The SEARCH_WEB job of one Case: its runs, the Case's revisions, the kept pages the runs share, and the job lease.
   Each action is one database transaction or one outside call of SearchService, KeptPages, CaseSearchJob, JobStore,
   PageStore. An attempt may stop between any two actions (Crash) or outlive its lease (Expire). *)
EXTENDS Naturals, Sequences, FiniteSets

CONSTANTS
  Runs, Pages,
  MaxAttempts,
  MaxLost,        \* crashes and lease expiries in all
  MaxFails,       \* failed outside calls in all
  MaxInputs,      \* re-analyses on request that drop the found files
  MaxReruns,      \* operator reruns
  StoreFirst,     \* TRUE: the answer is stored before its pages are submitted; FALSE: the code before the change
  GapInWrite,     \* TRUE: a lease may pass to another worker between its renewal and the write it covers
  GuardedSave     \* TRUE: a run is written only under its job's lease (one statement); FALSE: the code before the change

None == 0
Slots == {1, 2}

VARIABLES job, run, intent, w, revs, page, pjob, asks, lostR, lost, fails, inputs, reruns
vars == <<job, run, intent, w, revs, page, pjob, asks, lostR, lost, fails, inputs, reruns>>

Idle == [pc |-> "idle", copy |-> [st |-> "QUEUED", searched |-> FALSE, submitted |-> FALSE, rev |-> None], basis |-> 0,
         pinned |-> {}, rev |-> None, gone |-> {}, ok |-> FALSE]
NoIntent == [basis |-> 0, files |-> {}]

Init ==
  /\ job = [r \in Runs |-> [st |-> "PENDING", att |-> 0, owner |-> None]]
  /\ run = [r \in Runs |-> Idle.copy]
  /\ intent = [r \in Runs |-> NoIntent]
  /\ w = [r \in Runs |-> [s \in Slots |-> Idle]]
  /\ revs = <<[writer |-> None, files |-> {}]>>
  /\ page = [p \in Pages |-> "ABSENT"]
  /\ pjob = [p \in Pages |-> "NONE"]
  /\ asks = [r \in Runs |-> 0]
  /\ lostR = [r \in Runs |-> 0]
  /\ lost = 0 /\ fails = 0 /\ inputs = 0 /\ reruns = 0

Cur == Len(revs)
Held(n) == {f[1] : f \in revs[n].files}
Owns(r, s) == job[r].st = "RUNNING" /\ job[r].owner = s
Goto(r, s, new) == w' = [w EXCEPT ![r][s] = new]
At(r, s, pc) == w[r][s].pc = pc
Budgets == <<asks, lostR, lost, fails, inputs, reruns>>

(* ---- the job store ---- *)
FailRun(r) == IF run[r].st # "COMPLETED" THEN [run EXCEPT ![r].st = "FAILED"] ELSE run

\* Job.Fail: retry, or dead letter with the run failed in the same transaction; nothing when the lease is another's.
EndFailed(r, s) ==
  /\ Goto(r, s, Idle)
  /\ IF ~Owns(r, s) THEN UNCHANGED <<job, run>>
     ELSE IF job[r].att >= MaxAttempts
          THEN job' = [job EXCEPT ![r] = [st |-> "DEAD", att |-> @.att, owner |-> None]] /\ run' = FailRun(r)
          ELSE job' = [job EXCEPT ![r] = [st |-> "PENDING", att |-> @.att, owner |-> None]] /\ UNCHANGED run

EndDeferred(r, s) ==
  /\ Goto(r, s, Idle)
  /\ job' = IF Owns(r, s) THEN [job EXCEPT ![r] = [st |-> "PENDING", att |-> @.att - 1, owner |-> None]] ELSE job
  /\ UNCHANGED run

Claim(r, s) ==
  /\ job[r].st = "PENDING" /\ At(r, s, "idle")
  /\ job' = [job EXCEPT ![r] = [st |-> "RUNNING", att |-> @.att + 1, owner |-> s]]
  /\ Goto(r, s, [Idle EXCEPT !.pc = "read"])
  /\ UNCHANGED <<run, intent, revs, page, pjob, Budgets>>

\* Job.ReclaimExpired of a job whose worker is gone.
Reclaim(r) ==
  /\ job[r].st = "RUNNING" /\ At(r, job[r].owner, "idle")
  /\ IF job[r].att >= MaxAttempts
     THEN job' = [job EXCEPT ![r] = [st |-> "DEAD", att |-> @.att, owner |-> None]] /\ run' = FailRun(r)
     ELSE job' = [job EXCEPT ![r] = [st |-> "PENDING", att |-> @.att, owner |-> None]] /\ UNCHANGED run
  /\ UNCHANGED <<intent, w, revs, page, pjob, Budgets>>

InGap(pc) == pc \in {"save1.w", "save2.w", "intent.w", "case.w", "done.w"}

\* The lease passes while the attempt still runs. Between a renewal and its write only when GapInWrite.
Expire(r) ==
  /\ job[r].st = "RUNNING" /\ lost < MaxLost /\ ~At(r, job[r].owner, "idle")
  /\ (InGap(w[r][job[r].owner].pc) => GapInWrite)
  /\ IF job[r].att >= MaxAttempts
     THEN job' = [job EXCEPT ![r] = [st |-> "DEAD", att |-> @.att, owner |-> None]] /\ run' = FailRun(r)
     ELSE job' = [job EXCEPT ![r] = [st |-> "PENDING", att |-> @.att, owner |-> None]] /\ UNCHANGED run
  /\ lost' = lost + 1 /\ lostR' = [lostR EXCEPT ![r] = @ + 1]
  /\ UNCHANGED <<intent, w, revs, page, pjob, asks, fails, inputs, reruns>>

Crash(r, s) ==
  /\ ~At(r, s, "idle") /\ lost < MaxLost
  /\ Goto(r, s, Idle)
  /\ lost' = lost + 1 /\ lostR' = [lostR EXCEPT ![r] = @ + 1]
  /\ UNCHANGED <<job, run, intent, revs, page, pjob, asks, fails, inputs, reruns>>

Rerun(r) ==
  /\ job[r].st = "DEAD" /\ reruns < MaxReruns
  /\ reruns' = reruns + 1
  /\ job' = [job EXCEPT ![r] = [st |-> "PENDING", att |-> 0, owner |-> None]]
  /\ run' = IF run[r].st = "FAILED" THEN [run EXCEPT ![r].st = IF run[r].searched THEN "WAITING" ELSE "QUEUED"] ELSE run
  /\ UNCHANGED <<intent, w, revs, page, pjob, asks, lostR, lost, fails, inputs>>

(* ---- an attempt ---- *)
Read(r, s) ==
  /\ At(r, s, "read")
  /\ LET c == run[r] IN
     Goto(r, s, [Idle EXCEPT !.copy = c, !.basis = Cur, !.rev = c.rev,
        !.pc = IF c.st = "COMPLETED" THEN "finish"
               ELSE IF ~c.searched THEN "ask" ELSE IF ~c.submitted THEN "submit" ELSE "settle"])
  /\ UNCHANGED <<job, run, intent, revs, page, pjob, Budgets>>

Ask(r, s) ==
  /\ At(r, s, "ask")
  /\ asks' = [asks EXCEPT ![r] = @ + 1]
  /\ Goto(r, s, [w[r][s] EXCEPT !.pc = IF StoreFirst THEN "save1" ELSE "submit",
                                !.copy = [@ EXCEPT !.st = "WAITING", !.searched = StoreFirst]])
  /\ UNCHANGED <<job, run, intent, revs, page, pjob, lostR, lost, fails, inputs, reruns>>

\* The provider or the platform fails the call.
CallFails(r, s) ==
  /\ (At(r, s, "ask") \/ At(r, s, "submit")) /\ fails < MaxFails
  /\ fails' = fails + 1
  /\ EndFailed(r, s)
  /\ UNCHANGED <<intent, revs, page, pjob, asks, lostR, lost, inputs, reruns>>

\* BeforeWrite: the lease renewed, or the attempt ends (its failure write then finds the lease gone too).
Renew(r, s, from, to) ==
  /\ At(r, s, from)
  /\ IF Owns(r, s) THEN Goto(r, s, [w[r][s] EXCEPT !.pc = to]) /\ UNCHANGED <<job, run>>
     ELSE EndFailed(r, s)
  /\ UNCHANGED <<intent, revs, page, pjob, Budgets>>

SaveRun(r, s, from, new, next) ==
  /\ At(r, s, from)
  /\ IF GuardedSave /\ ~Owns(r, s)
     THEN Goto(r, s, Idle) /\ UNCHANGED run
     ELSE run' = [run EXCEPT ![r] = new] /\ Goto(r, s, [w[r][s] EXCEPT !.pc = next, !.copy = new])
  /\ UNCHANGED <<job, intent, revs, page, pjob, Budgets>>

Save1(r, s) == SaveRun(r, s, "save1.w", w[r][s].copy, "submit")
Save2(r, s) == SaveRun(r, s, "save2.w", [w[r][s].copy EXCEPT !.st = "WAITING", !.searched = TRUE, !.submitted = TRUE], "settle")
SaveDone(r, s) == SaveRun(r, s, "done.w", [w[r][s].copy EXCEPT !.st = "COMPLETED", !.rev = w[r][s].rev], "release")

\* PageStore.QueueAsync: the pages marked in one write, their jobs queued in the next.
Mark(r, s, from, to) ==
  /\ At(r, s, from)
  /\ page' = [p \in Pages |-> IF page[p] = "ABSENT" THEN "PENDING" ELSE page[p]]
  /\ Goto(r, s, [w[r][s] EXCEPT !.pc = to])
  /\ UNCHANGED <<job, run, intent, revs, pjob, Budgets>>

QueueJobs(r, s, from, to) ==
  /\ At(r, s, from)
  /\ pjob' = [p \in Pages |-> IF page[p] = "PENDING" /\ pjob[p] = "NONE" THEN "PENDING" ELSE pjob[p]]
  /\ Goto(r, s, [w[r][s] EXCEPT !.pc = to])
  /\ UNCHANGED <<job, run, intent, revs, page, Budgets>>

\* The kept pages read: one gone is submitted again and the job waits; one pending waits, or, the wait over, is left out.
Settle(r, s) ==
  /\ At(r, s, "settle")
  /\ UNCHANGED <<intent, revs, page, pjob, Budgets>>
  /\ \/ (\E p \in Pages : page[p] = "ABSENT") /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "resubmit"]) /\ UNCHANGED <<job, run>>
     \/ (\A p \in Pages : page[p] # "ABSENT") /\ (\E p \in Pages : page[p] = "PENDING") /\ EndDeferred(r, s)
     \/ /\ \A p \in Pages : page[p] # "ABSENT"
        /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "written", !.pinned = {p \in Pages : page[p] = "READ"}])
        /\ UNCHANGED <<job, run>>

DeferAfterResubmit(r, s) ==
  /\ At(r, s, "resubmitted") /\ EndDeferred(r, s)
  /\ UNCHANGED <<intent, revs, page, pjob, Budgets>>

\* WrittenAsync: the earliest revision after the intent's basis, up to the one this attempt read, holding one of its files.
Written(r, s) ==
  /\ At(r, s, "written")
  /\ LET i == intent[r]
         found == {n \in (i.basis + 1)..w[r][s].basis : i.basis > 0 /\ i.files \cap revs[n].files # {}}
         new == {<<p, r>> : p \in w[r][s].pinned \ Held(w[r][s].basis)}
     IN IF found # {} THEN Goto(r, s, [w[r][s] EXCEPT !.pc = "done", !.rev = CHOOSE n \in found : \A m \in found : n <= m])
        ELSE IF new = {} THEN Goto(r, s, [w[r][s] EXCEPT !.pc = "done", !.rev = None])
        ELSE Goto(r, s, [w[r][s] EXCEPT !.pc = "intent"])
  /\ UNCHANGED <<job, run, intent, revs, page, pjob, Budgets>>

SaveIntent(r, s) ==
  /\ At(r, s, "intent.w")
  /\ IF GuardedSave /\ ~Owns(r, s)
     THEN Goto(r, s, Idle) /\ UNCHANGED intent
     ELSE /\ intent' = [intent EXCEPT ![r] = [basis |-> w[r][s].basis, files |-> {<<p, r>> : p \in w[r][s].pinned \ Held(w[r][s].basis)}]]
          /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "case"])
  /\ UNCHANGED <<job, run, revs, page, pjob, Budgets>>

\* AcceptAnalysis: refused when another revision came first (INPUT_SUPERSEDED, deferred).
WriteCase(r, s) ==
  /\ At(r, s, "case.w")
  /\ IF Cur = w[r][s].basis
     THEN /\ revs' = Append(revs, [writer |-> r, files |-> revs[Cur].files \cup {<<p, r>> : p \in w[r][s].pinned \ Held(Cur)}])
          /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "done", !.rev = Cur + 1]) /\ UNCHANGED <<job, run>>
     ELSE EndDeferred(r, s) /\ UNCHANGED revs
  /\ UNCHANGED <<intent, page, pjob, Budgets>>

\* ReleaseAsync: the pages' jobs deleted, then the pages, each only while the page is not PENDING.
ForgetJobs(r, s) ==
  /\ At(r, s, "release")
  /\ LET gone == {p \in Pages : page[p] \in {"READ", "FAILED"}} IN
     /\ pjob' = [p \in Pages |-> IF p \in gone THEN "NONE" ELSE pjob[p]]
     /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "remove", !.gone = gone])
  /\ UNCHANGED <<job, run, intent, revs, page, Budgets>>

RemovePages(r, s) ==
  /\ At(r, s, "remove")
  /\ page' = [p \in Pages |-> IF p \in w[r][s].gone /\ page[p] \in {"READ", "FAILED"} THEN "ABSENT" ELSE page[p]]
  /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "finish"])
  /\ UNCHANGED <<job, run, intent, revs, pjob, Budgets>>

\* Job.Complete.
Finish(r, s) ==
  /\ At(r, s, "finish")
  /\ job' = IF Owns(r, s) THEN [job EXCEPT ![r] = [st |-> "SUCCEEDED", att |-> @.att, owner |-> None]] ELSE job
  /\ Goto(r, s, Idle)
  /\ UNCHANGED <<run, intent, revs, page, pjob, Budgets>>

Step(r, s) ==
  \/ Read(r, s) \/ Ask(r, s)
  \/ Renew(r, s, "save1", "save1.w") \/ Save1(r, s)
  \/ Mark(r, s, "submit", "queue") \/ QueueJobs(r, s, "queue", "save2")
  \/ Renew(r, s, "save2", "save2.w") \/ Save2(r, s)
  \/ Settle(r, s)
  \/ Mark(r, s, "resubmit", "requeue") \/ QueueJobs(r, s, "requeue", "resubmitted") \/ DeferAfterResubmit(r, s)
  \/ Written(r, s)
  \/ Renew(r, s, "intent", "intent.w") \/ SaveIntent(r, s)
  \/ Renew(r, s, "case", "case.w") \/ WriteCase(r, s)
  \/ Renew(r, s, "done", "done.w") \/ SaveDone(r, s)
  \/ ForgetJobs(r, s) \/ RemovePages(r, s) \/ Finish(r, s)

(* ---- the pages' own FETCH_PAGE jobs, whose lease rules are the same and not modelled again ---- *)
FetchClaim(p) == pjob[p] = "PENDING" /\ pjob' = [pjob EXCEPT ![p] = "RUNNING"]
                 /\ UNCHANGED <<job, run, intent, w, revs, page, Budgets>>
FetchSave(p) == /\ pjob[p] = "RUNNING" /\ page[p] = "PENDING"
                /\ \/ page' = [page EXCEPT ![p] = "READ"] /\ UNCHANGED pjob
                   \/ page' = [page EXCEPT ![p] = "FAILED"] /\ pjob' = [pjob EXCEPT ![p] = "DEAD"]
                /\ UNCHANGED <<job, run, intent, w, revs, Budgets>>
FetchFinish(p) == /\ pjob[p] = "RUNNING" /\ page[p] \in {"READ", "FAILED"}
                  /\ pjob' = [pjob EXCEPT ![p] = "DONE"]
                  /\ UNCHANGED <<job, run, intent, w, revs, page, Budgets>>
\* QueueStrandedAsync.
Repair(p) == /\ page[p] = "PENDING" /\ pjob[p] = "NONE"
             /\ pjob' = [pjob EXCEPT ![p] = "PENDING"]
             /\ UNCHANGED <<job, run, intent, w, revs, page, Budgets>>

\* A re-analysis on request whose files leave out the found pages.
NewInput == /\ inputs < MaxInputs /\ inputs' = inputs + 1
            /\ revs' = Append(revs, [writer |-> None, files |-> {}])
            /\ UNCHANGED <<job, run, intent, w, page, pjob, asks, lostR, lost, fails, reruns>>

Next ==
  \/ \E r \in Runs : Reclaim(r) \/ Expire(r) \/ Rerun(r) \/ \E s \in Slots : Claim(r, s) \/ Step(r, s) \/ CallFails(r, s) \/ Crash(r, s)
  \/ \E p \in Pages : FetchClaim(p) \/ FetchSave(p) \/ FetchFinish(p) \/ Repair(p)
  \/ NewInput

Fair ==
  /\ \A r \in Runs : WF_vars(Reclaim(r)) /\ WF_vars(\E s \in Slots : Claim(r, s)) /\ \A s \in Slots : WF_vars(Step(r, s))
  /\ \A p \in Pages : WF_vars(FetchClaim(p)) /\ WF_vars(FetchSave(p)) /\ WF_vars(FetchFinish(p)) /\ WF_vars(Repair(p))

Spec == Init /\ [][Next]_vars /\ Fair

(* ---- what must hold ---- *)
Ended(r) == run[r].st \in {"COMPLETED", "FAILED"}
WrittenBy(r) == {n \in 1..Cur : revs[n].writer = r}

\* Paid, and carrying the subject's name: asked again only after an attempt was lost or the provider's own call failed.
NoRepeatedAsk == \A r \in Runs : asks[r] <= 1 + lostR[r]
OneRevisionPerRun == \A r \in Runs : Cardinality(WrittenBy(r)) <= 1
\* A finished run names the revision it wrote, and only that one.
RunNamesItsRevision == \A r \in Runs : run[r].st = "COMPLETED" => WrittenBy(r) = IF run[r].rev = None THEN {} ELSE {run[r].rev}
NoRunBehindAnEndedJob == \A r \in Runs : job[r].st \in {"SUCCEEDED", "DEAD"} => Ended(r)
SucceededIsCompleted == \A r \in Runs : job[r].st = "SUCCEEDED" => run[r].st = "COMPLETED"
NoPageBehindAnEndedJob == \A p \in Pages : page[p] = "PENDING" => pjob[p] \notin {"DONE", "DEAD"}
CompletedStays == [][\A r \in Runs : run[r].st = "COMPLETED" => run'[r].st = "COMPLETED"]_vars
EveryRunEnds == \A r \in Runs : <>[]Ended(r)
=============================================================================

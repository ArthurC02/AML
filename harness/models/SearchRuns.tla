----------------------------- MODULE SearchRuns -----------------------------
(* The SEARCH_WEB job of one Case: its runs, the Case's revisions, the pages found that the runs share, and the job lease.
   Each action is one database transaction or one outside call of SearchService, GroundingSearch, KeptPages, CaseSearchJob,
   JobStore, PageStore. An attempt may stop between any two actions (Crash) or outlive its lease (Expire). *)
EXTENDS Naturals, Sequences, FiniteSets

CONSTANTS
  Runs, Pages,
  Queries,        \* of each run; every answer names every page
  MaxAttempts,
  MaxLost,        \* crashes and lease expiries in all
  MaxFails,       \* failed outside calls in all
  MaxInputs,      \* re-analyses on request that drop the found files
  MaxReruns,      \* operator reruns
  SaveEach,       \* TRUE: the run is stored after each query; FALSE: only once all are asked
  GapInWrite,     \* TRUE: a lease may pass to another worker between its renewal and the write it covers
  GuardedSave,    \* TRUE: a run is written only under its job's lease (one statement); FALSE: the code before the change
  Announces       \* TRUE: an attempt after an announced write always writes a revision; FALSE: only when it has something new

None == 0
Slots == {1, 2}

VARIABLES job, run, intent, w, revs, page, pjob, asks, lostR, lost, fails, inputs, reruns
vars == <<job, run, intent, w, revs, page, pjob, asks, lostR, lost, fails, inputs, reruns>>

\* unsent: the pages could not be submitted, by any query so far; unread: a page the run should have read was not.
Idle == [pc |-> "idle", copy |-> [st |-> "QUEUED", asked |-> 0, searched |-> FALSE, rev |-> None, unsent |-> FALSE], basis |-> 0,
         pinned |-> {}, unread |-> FALSE, new |-> {}, rev |-> None]
NoIntent == [basis |-> 0, files |-> {}]

Init ==
  /\ job = [r \in Runs |-> [st |-> "PENDING", att |-> 0, owner |-> None]]
  /\ run = [r \in Runs |-> Idle.copy]
  /\ intent = [r \in Runs |-> NoIntent]
  /\ w = [r \in Runs |-> [s \in Slots |-> Idle]]
  /\ revs = <<[writer |-> None, files |-> {}, unread |-> FALSE]>>
  /\ page = [p \in Pages |-> "ABSENT"]
  /\ pjob = [p \in Pages |-> "NONE"]
  /\ asks = [r \in Runs |-> [q \in 1..Queries |-> 0]]
  /\ lostR = [r \in Runs |-> 0]
  /\ lost = 0 /\ fails = 0 /\ inputs = 0 /\ reruns = 0

Cur == Len(revs)
\* A file is named by what it holds and the run that wrote it; Said is the one that says what the run left unread, a revision's
\* `unread` what its latest says.
Said == 0
Held(n) == {f[1] : f \in revs[n].files} \ {Said}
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

\* A query sent, or about to be, whose answer is not stored: only an attempt lost here may repeat it.
Unstored(pc) == pc \in {"ask.w", "submit", "queue", "save1", "save1.w"}
LostWith(r, s) == lostR' = IF Unstored(w[r][s].pc) THEN [lostR EXCEPT ![r] = @ + 1] ELSE lostR

InGap(pc) == pc \in {"ask.w", "save1.w", "save2.w", "intent.w", "case.w", "done.w"}

\* The lease passes while the attempt still runs. Between a renewal and its write only when GapInWrite.
Expire(r) ==
  /\ job[r].st = "RUNNING" /\ lost < MaxLost /\ ~At(r, job[r].owner, "idle")
  /\ (InGap(w[r][job[r].owner].pc) => GapInWrite)
  /\ IF job[r].att >= MaxAttempts
     THEN job' = [job EXCEPT ![r] = [st |-> "DEAD", att |-> @.att, owner |-> None]] /\ run' = FailRun(r)
     ELSE job' = [job EXCEPT ![r] = [st |-> "PENDING", att |-> @.att, owner |-> None]] /\ UNCHANGED run
  /\ lost' = lost + 1 /\ LostWith(r, job[r].owner)
  /\ UNCHANGED <<intent, w, revs, page, pjob, asks, fails, inputs, reruns>>

Crash(r, s) ==
  /\ ~At(r, s, "idle") /\ lost < MaxLost
  /\ Goto(r, s, Idle)
  /\ lost' = lost + 1 /\ LostWith(r, s)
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
               ELSE IF c.searched THEN "settle" ELSE IF c.asked = Queries THEN "save2" ELSE "ask"])
  /\ UNCHANGED <<job, run, intent, revs, page, pjob, Budgets>>

AfterQuery(c) == IF c.asked = Queries THEN "save2" ELSE "ask"

\* The next query, sent under a lease just renewed and answered by the provider; its pages are submitted in the same call.
Ask(r, s) ==
  /\ At(r, s, "ask.w")
  /\ asks' = [asks EXCEPT ![r][w[r][s].copy.asked + 1] = @ + 1]
  /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "submit"])
  /\ UNCHANGED <<job, run, intent, revs, page, pjob, lostR, lost, fails, inputs, reruns>>

\* The provider has answered and the pages cannot be submitted: the answer is given all the same, and stored.
SubmitFails(r, s) ==
  /\ At(r, s, "submit") /\ fails < MaxFails
  /\ fails' = fails + 1
  /\ LET c == [w[r][s].copy EXCEPT !.asked = @ + 1, !.unsent = @ \/ w[r][s].copy.asked = 0] IN
     Goto(r, s, [w[r][s] EXCEPT !.copy = c, !.pc = IF SaveEach THEN "save1" ELSE AfterQuery(c)])
  /\ UNCHANGED <<job, run, intent, revs, page, pjob, asks, lostR, lost, inputs, reruns>>

\* The call fails, before the provider answered or after: then the answer is lost on its way.
CallFails(r, s) ==
  /\ (At(r, s, "ask.w") \/ At(r, s, "submit")) /\ fails < MaxFails
  /\ fails' = fails + 1
  /\ lostR' = IF At(r, s, "submit") THEN [lostR EXCEPT ![r] = @ + 1] ELSE lostR
  /\ EndFailed(r, s)
  /\ UNCHANGED <<intent, revs, page, pjob, asks, lost, inputs, reruns>>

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

Save1(r, s) == SaveRun(r, s, "save1.w", w[r][s].copy, AfterQuery(w[r][s].copy))
Save2(r, s) == SaveRun(r, s, "save2.w", [w[r][s].copy EXCEPT !.st = "WAITING", !.searched = TRUE], "settle")
SaveDone(r, s) == SaveRun(r, s, "done.w", [w[r][s].copy EXCEPT !.st = "COMPLETED", !.rev = w[r][s].rev], "finish")

\* PageStore.QueueAsync: the pages marked in one write, their jobs queued in the next.
Mark(r, s) ==
  /\ At(r, s, "submit")
  /\ page' = [p \in Pages |-> IF page[p] = "ABSENT" THEN "PENDING" ELSE page[p]]
  /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "queue"])
  /\ UNCHANGED <<job, run, intent, revs, pjob, Budgets>>

QueueJobs(r, s) ==
  /\ At(r, s, "queue")
  /\ pjob' = [p \in Pages |-> IF page[p] = "PENDING" /\ pjob[p] = "NONE" THEN "PENDING" ELSE pjob[p]]
  /\ LET c == [w[r][s].copy EXCEPT !.asked = @ + 1, !.unsent = FALSE] IN
     Goto(r, s, [w[r][s] EXCEPT !.copy = c, !.pc = IF SaveEach THEN "save1" ELSE AfterQuery(c)])
  /\ UNCHANGED <<job, run, intent, revs, page, Budgets>>

\* The kept pages read: one pending waits, or, the wait over, is left out; one gone is left out, never asked for again.
Settle(r, s) ==
  /\ At(r, s, "settle")
  /\ UNCHANGED <<intent, revs, page, pjob, Budgets>>
  /\ \/ (\E p \in Pages : page[p] = "PENDING") /\ EndDeferred(r, s)
     \/ /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "written", !.pinned = {p \in Pages : page[p] = "READ"},
                       !.unread = w[r][s].copy.unsent \/ \E p \in Pages : page[p] # "READ"])
        /\ UNCHANGED <<job, run>>

\* Updated: the pages not held yet, and what was not read where the Case says otherwise, or where an earlier attempt that announced
\* its write on this same revision may still stand before it: that write is then refused.
New(r, s) ==
  LET b == w[r][s].basis IN
  {<<p, r>> : p \in w[r][s].pinned \ Held(b)}
    \cup (IF w[r][s].unread # revs[b].unread \/ (Announces /\ intent[r].basis = b) THEN {<<Said, r>>} ELSE {})

\* WrittenAsync: the earliest revision after the intent's basis, up to the one this attempt read, holding one of its files.
Written(r, s) ==
  /\ At(r, s, "written")
  /\ LET i == intent[r]
         found == {n \in (i.basis + 1)..w[r][s].basis : i.basis > 0 /\ i.files \cap revs[n].files # {}}
     IN IF found # {} THEN Goto(r, s, [w[r][s] EXCEPT !.pc = "done", !.rev = CHOOSE n \in found : \A m \in found : n <= m])
        ELSE IF New(r, s) = {} THEN Goto(r, s, [w[r][s] EXCEPT !.pc = "done", !.rev = None])
        ELSE Goto(r, s, [w[r][s] EXCEPT !.pc = "intent"])
  /\ UNCHANGED <<job, run, intent, revs, page, pjob, Budgets>>

SaveIntent(r, s) ==
  /\ At(r, s, "intent.w")
  /\ IF GuardedSave /\ ~Owns(r, s)
     THEN Goto(r, s, Idle) /\ UNCHANGED intent
     ELSE /\ intent' = [intent EXCEPT ![r] = [basis |-> w[r][s].basis, files |-> @.files \cup New(r, s)]]
          /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "case", !.new = New(r, s)])
  /\ UNCHANGED <<job, run, revs, page, pjob, Budgets>>

\* AcceptAnalysis: refused when another revision came first (INPUT_SUPERSEDED, deferred).
WriteCase(r, s) ==
  /\ At(r, s, "case.w")
  /\ IF Cur = w[r][s].basis
     THEN /\ revs' = Append(revs, LET new == w[r][s].new IN
               [writer |-> r, files |-> {f \in revs[Cur].files : f[1] # Said \/ <<Said, r>> \notin new} \cup new,
                unread |-> IF <<Said, r>> \in new THEN w[r][s].unread ELSE revs[Cur].unread])
          /\ Goto(r, s, [w[r][s] EXCEPT !.pc = "done", !.rev = Cur + 1]) /\ UNCHANGED <<job, run>>
     ELSE EndDeferred(r, s) /\ UNCHANGED revs
  /\ UNCHANGED <<intent, page, pjob, Budgets>>

\* Job.Complete.
Finish(r, s) ==
  /\ At(r, s, "finish")
  /\ job' = IF Owns(r, s) THEN [job EXCEPT ![r] = [st |-> "SUCCEEDED", att |-> @.att, owner |-> None]] ELSE job
  /\ Goto(r, s, Idle)
  /\ UNCHANGED <<run, intent, revs, page, pjob, Budgets>>

Step(r, s) ==
  \/ Read(r, s) \/ Renew(r, s, "ask", "ask.w") \/ Ask(r, s)
  \/ Renew(r, s, "save1", "save1.w") \/ Save1(r, s)
  \/ Mark(r, s) \/ QueueJobs(r, s)
  \/ Renew(r, s, "save2", "save2.w") \/ Save2(r, s)
  \/ Settle(r, s)
  \/ Written(r, s)
  \/ Renew(r, s, "intent", "intent.w") \/ SaveIntent(r, s)
  \/ Renew(r, s, "case", "case.w") \/ WriteCase(r, s)
  \/ Renew(r, s, "done", "done.w") \/ SaveDone(r, s)
  \/ Finish(r, s)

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

(* ---- the transient bound: a page's jobs deleted, then the page, at any time, but only while it is not PENDING. ---- *)
ForgetJobs(p) == /\ page[p] \in {"READ", "FAILED"} /\ pjob[p] # "NONE"
                 /\ pjob' = [pjob EXCEPT ![p] = "NONE"]
                 /\ UNCHANGED <<job, run, intent, w, revs, page, Budgets>>
RemovePage(p) == /\ page[p] \in {"READ", "FAILED"} /\ pjob[p] = "NONE"
                 /\ page' = [page EXCEPT ![p] = "ABSENT"]
                 /\ UNCHANGED <<job, run, intent, w, revs, pjob, Budgets>>

\* A re-analysis on request whose files leave out the found pages.
NewInput == /\ inputs < MaxInputs /\ inputs' = inputs + 1
            /\ revs' = Append(revs, [writer |-> None, files |-> {}, unread |-> FALSE])
            /\ UNCHANGED <<job, run, intent, w, page, pjob, asks, lostR, lost, fails, reruns>>

Next ==
  \/ \E r \in Runs : Reclaim(r) \/ Expire(r) \/ Rerun(r) \/ \E s \in Slots : Claim(r, s) \/ Step(r, s) \/ CallFails(r, s) \/ SubmitFails(r, s) \/ Crash(r, s)
  \/ \E p \in Pages : FetchClaim(p) \/ FetchSave(p) \/ FetchFinish(p) \/ Repair(p) \/ ForgetJobs(p) \/ RemovePage(p)
  \/ NewInput

Fair ==
  /\ \A r \in Runs : WF_vars(Reclaim(r)) /\ WF_vars(\E s \in Slots : Claim(r, s)) /\ \A s \in Slots : WF_vars(Step(r, s))
  /\ \A p \in Pages : WF_vars(FetchClaim(p)) /\ WF_vars(FetchSave(p)) /\ WF_vars(FetchFinish(p)) /\ WF_vars(Repair(p))

Spec == Init /\ [][Next]_vars /\ Fair

(* ---- what must hold ---- *)
Ended(r) == run[r].st \in {"COMPLETED", "FAILED"}
WrittenBy(r) == {n \in 1..Cur : revs[n].writer = r}

\* Paid, and carrying the subject's name: a query is asked again only when an attempt or an answer was lost between its sending and the save.
NoRepeatedAsk == \A r \in Runs, q \in 1..Queries : asks[r][q] <= 1 + lostR[r]
OneRevisionPerRun == \A r \in Runs : Cardinality(WrittenBy(r)) <= 1
\* A finished run names the revision it wrote, and only that one.
RunNamesItsRevision == \A r \in Runs : run[r].st = "COMPLETED" => WrittenBy(r) = IF run[r].rev = None THEN {} ELSE {run[r].rev}
\* A run that could not submit its pages and wrote a revision says so in it.
TheCaseSaysWhatWasUnread == \A r \in Runs : run[r].st = "COMPLETED" /\ run[r].rev # None /\ run[r].unsent => revs[run[r].rev].unread
NoRunBehindAnEndedJob == \A r \in Runs : job[r].st \in {"SUCCEEDED", "DEAD"} => Ended(r)
SucceededIsCompleted == \A r \in Runs : job[r].st = "SUCCEEDED" => run[r].st = "COMPLETED"
NoPageBehindAnEndedJob == \A p \in Pages : page[p] = "PENDING" => pjob[p] \notin {"DONE", "DEAD"}
CompletedStays == [][\A r \in Runs : run[r].st = "COMPLETED" => run'[r].st = "COMPLETED"]_vars
EveryRunEnds == \A r \in Runs : <>[]Ended(r)
=============================================================================

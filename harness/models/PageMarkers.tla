------------------------------ MODULE PageMarkers ------------------------------
(* One page of the Cloud Storage page store (docs/plan/cloud-platform.md#state): the page object, changed only under its
   generation; the marker pending/<id>, whose generation is the work and names the task; the transient/ markers; the tasks,
   whose names stay taken for a day after they ended. Each action is ONE request to storage or to the queue. A process may stop
   (Crash) or stand still (Tick) between any two, and an answer may be lost and the request sent again. Time is a few whole
   steps: Grace, Day, the marker's wait with no page, and the longest a process lives. What is left out, and what the checks
   show: docs/plan/poc-delivery-plan.md#model-of-the-page-store.

   A world is a sequence of processes, each [k |-> kind]:
     "QT" a search's submit   "QK" a submit by URL       "KP" keep a page that is there   "OM" a submit that stopped at its marker
     "RA" a search asks again for a page that is there   "EX" the bound (repeats)         "SW" the sweep (repeats)
     "TK" one task delivery at a time *)
EXTENDS Integers, Sequences, FiniteSets, TLC

CONSTANTS Specs, Grace, Day, Abandoned, ProcLife, TMax, \* Day is the transient bound too
          Tries,       \* of a change (CloudPageStore.Tries)
          MaxAttempts, \* of a task
          MaxFaults,   \* stops and failed outside calls in all
          MaxLost,     \* lost answers in all
          Remark,      \* a write that stood still for the grace marks its work again
          Naming,      \* a task whose marker the page does not name makes the page name it
          GenDelete    \* a marker is deleted only at the generation it was read by

NoPage == [none |-> 1]
NoMarker == [nomk |-> 1]
Null == [null |-> 1]
Nil == [x \in {} |-> 0]
Procs == 1..Len(Specs)
Kind(p) == Specs[p].k

VARIABLES
  page, marker, transient, \* the bucket: the page's req is the request its fetch is of, its lr the latest; transient holds the
                           \* requests whose transient/ object is there
  tasks,                   \* [g |-> marker generation, att |-> attempts, en |-> when ended or -1]
  askedAt, nreq,           \* when each request was made, and how many
  gen, t, faults, lost,
  L,                       \* each process: where it is, and what it has read
  kept, bad                \* a kept page was written; facts were written for a transient page
vars == <<page, marker, transient, tasks, askedAt, nreq, gen, t, faults, lost, L, kept, bad>>

Pending(o) == o.st = "PEND"
FactsDue(o) == ~o.tr /\ ~o.fa /\ o.st = "READ"
Unfinished(o) == Pending(o) \/ FactsDue(o)

NewPage(r, tr) == [st |-> "PEND", req |-> r, lr |-> IF tr THEN r ELSE 0, tr |-> tr, mk |-> 0, fa |-> FALSE, fx |-> 0]
KeptOf(c) == IF c # NoPage /\ c.tr THEN [c EXCEPT !.tr = FALSE, !.lr = 0, !.mk = IF Pending(c) THEN c.mk ELSE 0] ELSE Null

(* The change functions of CloudPageStore, on the page as read; Null: no change. All submits are under one day's job. *)
Apply(f, c) ==
  CASE f.f = "Queued" -> IF c = NoPage THEN NewPage(f.r, f.tr) ELSE IF f.tr THEN Null ELSE KeptOf(c)
    [] f.f = "Kept"   -> KeptOf(c)
    [] f.f = "Again"  -> IF c # NoPage /\ c.tr /\ askedAt[c.lr] < askedAt[f.r] THEN [c EXCEPT !.lr = f.r] ELSE Null
    [] f.f = "Named"  -> IF c # NoPage /\ c.mk = f.rm THEN [c EXCEPT !.mk = f.g] ELSE Null
    [] f.f = "Saved"  -> IF c = NoPage \/ c.req # f.r \/ c.st = "READ" THEN Null
                         ELSE [c EXCEPT !.st = f.st, !.fx = f.r, !.mk = IF Pending(c) THEN c.mk ELSE 0]
    [] f.f = "Failed" -> IF c # NoPage /\ Pending(c) /\ c.mk = f.g THEN [c EXCEPT !.st = "FAIL"] ELSE Null
    [] f.f = "Facts"  -> IF c # NoPage /\ FactsDue(c) /\ c.fx = f.fx THEN [c EXCEPT !.fa = TRUE] ELSE Null

Same(c) == IF c = NoPage THEN page = NoPage ELSE page # NoPage /\ page.gen = c.gen
WithTask(g) == IF \E x \in tasks : x.g = g THEN tasks ELSE tasks \cup {[g |-> g, att |-> 0, en |-> -1]}
EndTask(g, done) == {IF x.g = g /\ x.en = -1 /\ (done \/ x.att >= MaxAttempts) THEN [x EXCEPT !.en = t] ELSE x : x \in tasks}

Blank == [pc |-> "idle", ret |-> "", t0 |-> 0, cur |-> NoPage, nxt |-> Null, tries |-> 0, ts |-> 0, mkn |-> 0, mg |-> 0, hd |-> NoPage,
          wr |-> FALSE, F |-> Nil, a |-> 0, sn |-> NoPage, last |-> FALSE, bef |-> 0, now |-> 0, todo |-> {}, x |-> 0, r |-> 0,
          abn |-> FALSE, mode |-> "", ph |-> 1]

Repeats(p) == Kind(p) \in {"TK", "SW", "EX"}

Init ==
  /\ page = NoPage /\ marker = NoMarker /\ transient = {} /\ tasks = {} /\ nreq = 0 /\ gen = 0 /\ t = 0 /\ faults = 0 /\ lost = 0
  /\ askedAt = [r \in Procs |-> -1]
  /\ kept = FALSE /\ bad = FALSE
  /\ L = [p \in Procs |-> [Blank EXCEPT !.pc = IF Repeats(p) THEN "idle" ELSE "start"]]

(* Every action is Do: the locals u of process p (0: none), and the shared variables ch changes. *)
Do(p, u, ch) ==
  /\ L' = IF p = 0 THEN L ELSE [L EXCEPT ![p] = IF "pc" \in DOMAIN u /\ u.pc \in {"idle", "done", "dead"} THEN [Blank EXCEPT !.pc = u.pc] ELSE u @@ L[p]]
  /\ page' = IF "page" \in DOMAIN ch THEN ch["page"] ELSE page
  /\ marker' = IF "marker" \in DOMAIN ch THEN ch["marker"] ELSE marker
  /\ transient' = IF "transient" \in DOMAIN ch THEN ch["transient"] ELSE transient
  /\ tasks' = IF "tasks" \in DOMAIN ch THEN ch["tasks"] ELSE tasks
  /\ askedAt' = IF "askedAt" \in DOMAIN ch THEN ch["askedAt"] ELSE askedAt
  /\ nreq' = IF "nreq" \in DOMAIN ch THEN ch["nreq"] ELSE nreq
  /\ gen' = IF "gen" \in DOMAIN ch THEN ch["gen"] ELSE gen
  /\ t' = IF "t" \in DOMAIN ch THEN ch["t"] ELSE t
  /\ faults' = IF "faults" \in DOMAIN ch THEN ch["faults"] ELSE faults
  /\ lost' = IF "lost" \in DOMAIN ch THEN ch["lost"] ELSE lost
  /\ bad' = IF "bad" \in DOMAIN ch THEN ch["bad"] ELSE bad
  /\ kept' = (kept \/ (page' # NoPage /\ ~page'.tr))

Alive(p) == t - L[p].t0 <= IF Kind(p) = "TK" THEN 1 ELSE ProcLife
At(p, c) == L[p].pc = c /\ Alive(p)
Marked == [marker |-> [g |-> gen + 1, at |-> t], gen |-> gen + 1]

(* TryChangeAsync: read, change, the transient marker, the marker, the page under its generation, the marker again. *)
Refused(p, back) == Do(p, IF L[p].tries + 1 < Tries THEN [tries |-> L[p].tries + 1, pc |-> back] ELSE [pc |-> "gave_up"], Nil)

CRead(p) == At(p, "c_read") /\
  LET n == Apply(L[p].F, page) IN
  IF n = Null THEN Do(p, [hd |-> page, wr |-> FALSE, pc |-> L[p].ret], Nil)
  ELSE Do(p, [cur |-> page, nxt |-> n, ts |-> t, pc |-> "c_transient"], Nil)

NewRequest(p) == L[p].nxt.tr /\ (L[p].cur = NoPage \/ L[p].nxt.lr # L[p].cur.lr)

CTransient(p) == At(p, "c_transient") /\
  Do(p, [pc |-> "c_mark"], IF NewRequest(p) THEN [transient |-> transient \cup {L[p].nxt.lr}] ELSE Nil)

CMark(p) == At(p, "c_mark") /\
  LET n == L[p].nxt IN
  IF n.mk = 0 /\ Unfinished(n)
  THEN \/ Do(p, [mkn |-> gen + 1, pc |-> "c_write"], Marked)
       \/ (lost < MaxLost /\ Do(p, [pc |-> "c_mark"], [lost |-> lost + 1] @@ Marked))
  ELSE Do(p, [mkn |-> n.mk, pc |-> "c_write"], Nil)

CWrite(p) == At(p, "c_write") /\
  LET w == [gen |-> gen + 1, mk |-> L[p].mkn] @@ L[p].nxt IN
  IF Same(L[p].cur)
  THEN \/ Do(p, [hd |-> w, wr |-> TRUE, pc |-> "c_check"], [page |-> w, gen |-> gen + 1])
       \/ (lost < MaxLost /\ Do(p, [mg |-> gen + 1, pc |-> "c_resend"], [page |-> w, gen |-> gen + 1, lost |-> lost + 1]))
  ELSE Refused(p, "c_read")

\* Sent again it is refused by its own landing, and read back.
CResend(p) == At(p, "c_resend") /\
  IF page # NoPage /\ page.gen = L[p].mg THEN Do(p, [hd |-> page, wr |-> TRUE, pc |-> "c_check"], Nil) ELSE Refused(p, "c_read")

CCheck(p) == At(p, "c_check") /\
  LET n == L[p].nxt IN
  IF Remark /\ n.mk = 0 /\ Unfinished(n) /\ t - L[p].ts >= Grace
  THEN Do(p, [pc |-> "c_remark"], IF NewRequest(p) THEN [transient |-> transient \cup {n.lr}] ELSE Nil)
  ELSE Do(p, [pc |-> L[p].ret], Nil)

CRemark(p) == At(p, "c_remark") /\ Do(p, [hd |-> [L[p].hd EXCEPT !.mk = gen + 1], pc |-> L[p].ret], Marked)

(* A submit (QueueAsync, or KeepAsync of a page that is there) and its task. *)
QStart(p) == Kind(p) \in {"QT", "QK"} /\ L[p].pc = "start" /\
  Do(p, [r |-> nreq + 1, t0 |-> t, ret |-> "q_made", pc |-> "c_read", F |-> [f |-> "Queued", r |-> nreq + 1, tr |-> (Kind(p) = "QT")]],
     [nreq |-> nreq + 1, askedAt |-> [askedAt EXCEPT ![nreq + 1] = t]])

KStart(p) == Kind(p) = "KP" /\ L[p].pc = "start" /\ Do(p, [t0 |-> t, ret |-> "kp_made", pc |-> "c_read", F |-> [f |-> "Kept"]], Nil)

\* SubmittedAsync of a search's submit: a new request of the page, and no new work.
AStart(p) == Kind(p) = "RA" /\ L[p].pc = "start" /\
  Do(p, [t0 |-> t, ret |-> "ra_made", pc |-> "c_read", F |-> [f |-> "Again", r |-> nreq + 1]],
     [nreq |-> nreq + 1, askedAt |-> [askedAt EXCEPT ![nreq + 1] = t]])

AMade(p) == At(p, "ra_made") /\ Do(p, [pc |-> "done"], Nil)

OStart(p) == Kind(p) = "OM" /\ L[p].pc = "start" /\ Do(p, [pc |-> "done"], Marked)

QMade(p) == At(p, "q_made") /\ Do(p, [pc |-> IF L[p].hd # NoPage /\ Unfinished(L[p].hd) THEN "q_task" ELSE "done"], Nil)

KMade(p) == At(p, "kp_made") /\ Do(p, [pc |-> IF L[p].wr /\ L[p].hd # NoPage /\ FactsDue(L[p].hd) THEN "q_task" ELSE "done"], Nil)

QTask(p) == At(p, "q_task") /\ Do(p, [pc |-> "done"], [tasks |-> WithTask(L[p].hd.mk)])

(* RemoveExpiredAsync, the transient bound: each transient marker listed past it; the page, then its own marker. *)
EStart(p) == Kind(p) = "EX" /\ L[p].pc = "idle" /\
  Do(p, [t0 |-> t, bef |-> t - Day, todo |-> {r \in transient : askedAt[r] <= t - Day}, pc |-> "x_pick"], Nil)

XPick(p) == At(p, "x_pick") /\
  IF L[p].todo = {} THEN Do(p, [pc |-> "idle"], Nil)
  ELSE \E r \in L[p].todo : Do(p, [x |-> r, todo |-> L[p].todo \ {r}, tries |-> 0, pc |-> "x_read"], Nil)

XRead(p) == At(p, "x_read") /\
  Do(p, [cur |-> page, pc |-> IF page = NoPage \/ ~page.tr \/ askedAt[page.lr] > L[p].bef THEN "x_not_due"
                              ELSE IF Pending(page) THEN "x_pick" ELSE "x_page"], Nil)

XPage(p) == At(p, "x_page") /\ IF Same(L[p].cur) THEN Do(p, [pc |-> "x_transient"], [page |-> NoPage]) ELSE Refused(p, "x_read")

XTransient(p) == At(p, "x_transient") /\ Do(p, [pc |-> "x_pick"], [transient |-> transient \ {L[p].cur.lr}])
XNotDue(p) == At(p, "x_not_due") /\ Do(p, [pc |-> "x_pick"], [transient |-> transient \ {L[p].x}])

(* SweepAsync: the marker's task made again; a day old, claimed and given up. *)
SStart(p) == Kind(p) = "SW" /\ L[p].pc = "idle" /\ Do(p, [t0 |-> t, now |-> t, pc |-> "s_list"], Nil)

SList(p) == At(p, "s_list") /\
  IF marker = NoMarker \/ marker.at > L[p].now - Grace THEN Do(p, [pc |-> "idle"], Nil)
  ELSE IF marker.at < L[p].now - Day
  THEN Do(p, [a |-> marker.g, abn |-> (L[p].now - marker.at > Day + Abandoned), mode |-> "sweep", pc |-> "k_read"], Nil)
  ELSE Do(p, [a |-> marker.g, pc |-> "s_task"], Nil)

STask(p) == At(p, "s_task") /\ Do(p, [pc |-> "idle"], [tasks |-> WithTask(L[p].a)])

(* ClaimAsync, FinishAsync and between them a task's work (PageWork) or the sweep's giving up (GiveUpAsync). *)
TDeliver(p) == Kind(p) = "TK" /\ L[p].pc = "idle" /\
  \E x \in tasks : x.en = -1 /\ x.att < MaxAttempts /\
    Do(p, [a |-> x.g, last |-> (x.att + 1 >= MaxAttempts), mode |-> "task", t0 |-> t, pc |-> "k_read"], [tasks |-> (tasks \ {x}) \cup {[x EXCEPT !.att = @ + 1]}])

KRead(p) == At(p, "k_read") /\ Do(p, [sn |-> page, pc |-> IF page = NoPage \/ page.mk = L[p].a \/ ~Naming THEN "k_step" ELSE "k_marker"], Nil)

KMarker(p) == At(p, "k_marker") /\
  IF marker # NoMarker /\ marker.g = L[p].a
  THEN Do(p, [F |-> [f |-> "Named", rm |-> L[p].sn.mk, g |-> L[p].a], tries |-> 0, ret |-> "k_named", pc |-> "c_read"], Nil)
  ELSE Do(p, [pc |-> "k_step"], Nil)

KNamed(p) == At(p, "k_named") /\ Do(p, [sn |-> L[p].hd, pc |-> "k_step"], Nil)

KStep(p) ==
  LET l == L[p]
      s == l.sn
      step == IF s = NoPage THEN "NotWritten" ELSE IF s.mk # l.a THEN "Superseded" ELSE IF Pending(s) THEN "Fetch"
              ELSE IF FactsDue(s) THEN "Facts" ELSE "Finish"
  IN At(p, "k_step") /\
  IF l.mode = "task"
  THEN Do(p, [pc |-> IF l.ph = 1 /\ step = "NotWritten" THEN "k_retry"
                     ELSE IF l.ph = 1 /\ step = "Fetch" THEN "k_fetch"
                     ELSE IF step = "Facts" THEN "k_facts" ELSE "k_finish"], Nil)
  ELSE CASE step = "Superseded" -> Do(p, [pc |-> "idle"], Nil)
         [] step = "NotWritten" -> Do(p, [pc |-> IF l.abn THEN "k_finish" ELSE "idle"], Nil)
         [] step = "Facts"      -> Do(p, [pc |-> "s_task"], Nil)
         [] step = "Fetch"      -> Do(p, [F |-> [f |-> "Failed", g |-> l.a], tries |-> 0, ret |-> "k_finish", pc |-> "c_read"], Nil)
         [] step = "Finish"     -> Do(p, [pc |-> "k_finish"], Nil)

KFetch(p) == At(p, "k_fetch") /\
  \/ \E st \in {"READ", "FAIL"} :
       Do(p, [F |-> [f |-> "Saved", r |-> L[p].sn.req, st |-> st], tries |-> 0, ret |-> "k_again", pc |-> "c_read"], Nil)
  \/ (faults < MaxFaults /\
       IF L[p].last
       THEN Do(p, [F |-> [f |-> "Failed", g |-> L[p].a], tries |-> 0, ret |-> "k_given_up", pc |-> "c_read"], [faults |-> faults + 1])
       ELSE Do(p, [pc |-> "k_retry"], [faults |-> faults + 1]))

KAgain(p) == At(p, "k_again") /\ Do(p, [ph |-> 2, pc |-> "k_read"], Nil)
KGivenUp(p) == At(p, "k_given_up") /\ Do(p, [pc |-> IF L[p].wr THEN "k_finish" ELSE "k_retry"], Nil)

KFacts(p) == At(p, "k_facts") /\
  \/ Do(p, [F |-> [f |-> "Facts", fx |-> L[p].sn.fx], tries |-> 0, ret |-> "k_finish", pc |-> "c_read"],
        [bad |-> bad \/ L[p].sn.tr \/ (page # NoPage /\ page.tr)])
  \/ (faults < MaxFaults /\ Do(p, [pc |-> "k_retry"], [faults |-> faults + 1]))

KFinish(p) == At(p, "k_finish") /\ Do(p, [pc |-> IF page = NoPage \/ ~Unfinished(page) THEN "k_delete" ELSE "k_done"], Nil)

KDelete(p) == At(p, "k_delete") /\
  Do(p, [pc |-> "k_done"], [marker |-> IF ~GenDelete \/ (marker # NoMarker /\ marker.g = L[p].a) THEN NoMarker ELSE marker])

KDone(p) == At(p, "k_done") /\ Do(p, [pc |-> "idle"], IF L[p].mode = "task" THEN [tasks |-> EndTask(L[p].a, TRUE)] ELSE Nil)

KRetry(p) == At(p, "k_retry") /\ Do(p, [pc |-> "idle"], [tasks |-> EndTask(L[p].a, FALSE)])

\* The end of a process that threw, stopped or outlived its time: a delivery is attempted again, a scheduled run comes again.
Ended(p) == [pc |-> IF Kind(p) = "TK" THEN "k_retry" ELSE IF Repeats(p) THEN "idle" ELSE "dead"]
Running(p) == L[p].pc \notin {"idle", "start", "dead", "done"}

GaveUp(p) == L[p].pc = "gave_up" /\ Do(p, Ended(p), Nil)

Gone(p) == ~Alive(p) /\ Running(p) /\
  IF Kind(p) = "TK" THEN Do(p, [pc |-> "idle"], [tasks |-> EndTask(L[p].a, FALSE)]) ELSE Do(p, Ended(p), Nil)

Crash(p) == faults < MaxFaults /\ Running(p) /\ Do(p, Ended(p), [faults |-> faults + 1])

Step(p) == \/ CRead(p) \/ CTransient(p) \/ CMark(p) \/ CWrite(p) \/ CResend(p) \/ CCheck(p) \/ CRemark(p)
           \/ QStart(p) \/ KStart(p) \/ OStart(p) \/ QMade(p) \/ KMade(p) \/ QTask(p)
           \/ AStart(p) \/ AMade(p)
           \/ EStart(p) \/ XPick(p) \/ XRead(p) \/ XPage(p) \/ XTransient(p) \/ XNotDue(p)
           \/ SStart(p) \/ SList(p) \/ STask(p)
           \/ TDeliver(p) \/ KRead(p) \/ KMarker(p) \/ KNamed(p) \/ KStep(p) \/ KFetch(p) \/ KAgain(p) \/ KGivenUp(p) \/ KFacts(p)
           \/ KFinish(p) \/ KDelete(p) \/ KDone(p) \/ KRetry(p) \/ GaveUp(p) \/ Gone(p)

Tick == t < TMax /\ Do(0, Nil, [t |-> t + 1])
FreeName == \E x \in tasks : x.en >= 0 /\ t - x.en >= Day /\ Do(0, Nil, [tasks |-> tasks \ {x}])

Next == (\E p \in Procs : Step(p) \/ Crash(p)) \/ Tick \/ FreeName

Spec == Init /\ [][Next]_vars /\ (\A p \in Procs : WF_vars(Step(p))) /\ WF_vars(Tick) /\ WF_vars(FreeName)

(* The worlds; a configuration names one (harness/check-models.ps1). *)
W(k) == [k |-> k]
SubmitSweepTask == <<W("QT"), W("SW"), W("TK")>>
TwoSubmitsTask == <<W("QT"), W("QK"), W("TK")>>
TwoSubmitsSweep == <<W("QT"), W("QK"), W("SW")>>
KeepTask == <<W("QT"), W("KP"), W("TK")>>
KeepSweep == <<W("QT"), W("KP"), W("SW")>>
BoundTask == <<W("QT"), W("RA"), W("EX"), W("TK")>>
BoundSweep == <<W("QT"), W("RA"), W("EX"), W("SW")>>
MarkerOverSweep == <<W("QT"), W("OM"), W("SW")>>

(* What must hold. *)
\* A page with a step left has a marker listed.
Listed == page # NoPage /\ Unfinished(page) => marker # NoMarker
\* No kept page is deleted.
KeptStays == kept => page # NoPage /\ ~page.tr
NoTransientFacts == ~bad
\* A fetch is stored only for the request it was begun for.
NoOlderFetch == page # NoPage /\ page.fx # 0 => page.fx = page.req

\* A page goes only once its latest request is as old as the bound, and never while its fetch is due.
HeldToItsBound == [][page # NoPage /\ page' = NoPage => page.tr /\ ~Pending(page) /\ askedAt[page.lr] <= t - Day]_vars

\* No page stays PENDING for ever behind a marker over a day old.
Stale == page # NoPage /\ Pending(page) /\ marker # NoMarker /\ t - marker.at > Day
PendingEnds == Stale ~> ~Stale
=============================================================================

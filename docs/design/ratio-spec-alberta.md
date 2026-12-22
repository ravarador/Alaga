# Alberta ratio specification

Dec 22, 2026. How Alaga checks ratios, and who has to be on duty, in an Alberta centre, with the
source of each rule. The 20 situations in section 2 are unit tests (`AlbertaRatioGuardTests`), in the
same order; the rules about who is on duty (A7) are in `StaffingGuardTests`, and those about each
person's certificate, record check and first aid (A8) in `AlbertaStaffRulesTests`. Ontario's rules are
in [ratio-spec.md](ratio-spec.md). The codes R1 to R9 on a finding are the same ones; R10 and R11 are
Alberta's alone.

**Status: for an Alberta director's review** (`docs/STATUS.md`, "Alberta", task 6). Section 3 lists
every place where the rules left a choice and Alaga made one.

Section numbers are those of Schedule 1 of the Early Learning and Child Care Regulation (Alta. Reg.
143/2008). Sources:

- [The regulation](https://kings-printer.alberta.ca/documents/Regs/2008_143.pdf). The King's
  Printer's site was offline on Dec 22, 2026, so what was read is
  [a daycare's copy](https://zahradaycare.ca/Alberta%20Childcare%20Regulation%20Actr%20Sept%202025.pdf),
  current to September 30, 2025. **UNVERIFIED** until it is compared with the official text.
- [Child Care Licensing Handbook, facility-based programs](https://open.alberta.ca/publications/child-care-licensing-handbook-facility-based-programs),
  September 2025 ("the handbook").
- [The province's summary of the February 1, 2021 changes](https://open.alberta.ca/dataset/7416669c-bc2e-4598-8f9c-0b25dbfc9e4f/resource/9f1c3a1d-31ad-4c05-929f-042033d23381/download/cs-changes-in-child-care-coming-into-effect-february-1-2021.pdf).
  Its chart has the same ratios and group sizes.

## 1. Rules

### A1. Ratios and largest groups

| Program | Age group | Children per staff member | At rest | Largest group | Source |
| --- | --- | --- | --- | --- | --- |
| Daycare | Under 12 months | 3 | 6 | 6 | s. 27(1), (2) |
| Daycare | 12 to under 19 months | 4 | 8 | 8 | s. 27(1), (2) |
| Daycare | 19 months to under 3 years | 6 | 12 | 12 | s. 27(1), (2) |
| Daycare | 3 to under 4 years | 8 | 16 | 16 | s. 27(1), (2) |
| Daycare | 4 years and older | 10 | 20 | 20 | s. 27(1), (2) |
| Out-of-school care | Every age | 15 | none | 30 | s. 27.1 |
| Preschool care | Under 3 years | 6 | none | none set | s. 27.2(1) |
| Preschool care | 3 years and older | 12 | none | none set | s. 27.2(1) |

The staff needed are rounded up: 7 two-year-olds need 2. Daycare is 4 or more hours in a row,
preschool care under 4 hours a day, and out-of-school care is for children in kindergarten and
school (s. 1).

There is no lower ratio when children arrive or leave, unlike Ontario's.

### A2. Who counts toward a ratio

| Signed in to the room | Daycare | Out-of-school care | Preschool care |
| --- | --- | --- | --- |
| Employee, or a student who is one | Yes | Yes | Yes |
| Program supervisor | Within the limit below | Yes, s. 27.1(2) | Yes, s. 27.2(1) |
| Parent volunteer | No | No | Yes, s. 27.2(2) |
| Other volunteer or student, visiting consultant | No | No | No |

Daycare and out-of-school care count "primary staff members": staff members of 16 or older whose
primary duty is childcare and who are actively supervising children (s. 1). Preschool care counts
staff members.

In daycare the supervisor counts all day "if the licensed capacity of the program requires less than
7 full-time primary staff members" (s. 27(6)). Alaga adds up what each daycare room's licensed
capacity needs at its awake ratio, and leaves out-of-school and preschool rooms out of the sum. From
7 on, the supervisor counts only while children are being dropped off or picked up, while another
staff member is unexpectedly absent, or when the province's director says so (s. 27(7)). A tablet
can't know any of those, so it doesn't count the supervisor and says why.

### A3. Rest

Daycare's second ratio applies "during all rest periods" (s. 27(2)), and a rest period is any period
during which a child is lying down to sleep or rest (s. 1). Alaga knows two things about rest:

1. **The room's rest period**, set by the director on Rooms, up to 4 hours (Alaga's limit, to catch
   typing mistakes). During it the rest ratio applies, unless a child is known to be up: one whose
   nap ended since the rest period began.
2. **The naps logged on the tablet.** Outside the rest period, the rest ratio applies only while
   every child in the room has a nap logged that hasn't ended. A nap left open for more than 6 hours
   stops counting.

One child up puts the whole room back on its full ratio. The tablet says "The rest ratio doesn't
apply while 1 child is up." The largest group stays the same at rest.

The month's ratio history on the dashboard follows the naps as they were last corrected. The
schedule check can't know who will nap when, so it goes by the rest periods alone.

### A4. Mixed ages

In daycare, a group of children of different ages goes by "the ages of the majority of the children
in the combined group", for the ratio, the rest ratio and the largest group (s. 27(3)). When two age
groups have the same number of children, the younger one's ratio applies (the handbook, "Mixed-age
groups").

So a room's own age group doesn't decide: 8 two-year-olds and 5 three-year-olds in a room for threes
follow the twos' ratio, and the tablet says so. An empty room shows its own.

Preschool care's section says nothing about mixed ages. Alaga goes by the youngest child there.
Out-of-school care has one ratio for every age.

A child too young for the room's program, such as a child of 18 months in preschool care, is a
breach: the program has no ratio for them (s. 1).

### A5. Infants stay apart

From 8:30 AM to 4:30 PM, a centre that provides daycare to 3 or more children under 19 months may not
include one in a combined group, unless the province's director exempted it (s. 27(4) and (5)). An
exemption lasts up to a year. Alaga counts the larger of two numbers: the places in the centre's
infant rooms, or its children under 19 months.

### A6. Two adults

While a group of 7 or more children is in care, at least 2 adult staff members are on duty
(s. 28(1)). "On duty" is being immediately available on the premises, inside or on the grounds (the
handbook), so they don't have to be in the same room.

- Every child on the premises counts, infants too.
- Any staff member of 18 or older counts, a cook on the schedule for example. Volunteers, students who
  aren't employees and visiting consultants don't.
- In preschool care a parent volunteer is one of the two (s. 28(2)), and it is enough that one of the
  two is an adult (s. 28(1)(c)). Alaga applies both only while every child present is in a preschool
  care room.
- With 1 to 6 children, one adult is enough.

### A7. Who else must be on duty

| Code | While children are there | Daycare | Out-of-school care | Preschool care | Source |
| --- | --- | --- | --- | --- | --- |
| R7 | Of the staff who count toward the ratios, at Level 2 or higher | 1 in 3, from 8:30 AM to 4:30 PM | 1 in 4 | 1 in 4 | ss. 30(a), 30.1(a), 30.2(1)(a) |
| R10 | The program supervisor, or a staff member designated to take their place | Yes | Yes | Not asked | s. 26(1) to (4) |
| R10 | A staff member with first aid | Yes | Yes | Yes | s. 25(3) |
| R11 | For each person under 18, staff or volunteer, their own adult at Level 2 or higher | Yes | Yes | Yes | s. 25(1.1), (1.2) |

The share in R7 is rounded up, and each program is counted on its own. A parent volunteer isn't staff, so
isn't counted either way.

Where each is checked:

- **The schedule** checks all four for each hour of the week, from the children's usual weeks and the
  shifts. It lists when someone is missing, under "Who must be on duty".
- **The tablet** shows R7, from the people signed in to the rooms. It says nothing about the other
  three, because the supervisor or a first aider may be in the building without being signed in to a
  room.
- **The tablet's note on being alone** (R11): someone under 18, or new and without a record check or a
  first certificate, may not have "unsupervised access" to children (ss. 25(1)(a), 25(2), 29(2) and
  30.2(2)). When nobody signed in to a room may be alone, the tablet says that another staff member has to
  supervise the room too. It is a note, not a breach, and doesn't say why: the reason is on the person's
  page in the office.

### A8. Each person's record

The Staff page keeps these, with the date each is due. A credential that is missing, overdue or due
within 30 days shows on the Staff and Inspection pages and on the organisation's dashboard.

| What | Rule | Source |
| --- | --- | --- |
| Certificate | Every educator is certified at Level 1, 2 or 3; someone new gets Level 1 within 6 months | ss. 29(1), (2), 30(b), 30.1(b), 30.2 |
| Certificate number or record | The centre keeps evidence of each certification | s. 23(1)(c) |
| Supervisor's certificate | Level 3, in daycare and out-of-school care | s. 26(1), (3) |
| Criminal record check with a vulnerable sector search | Dated at most 6 months before the first day, then every 3 years; someone new brings it within 8 weeks | s. 25(1)(a), (2) |
| First aid | At least 1 in 2 educators | s. 25(1)(b) |
| Age | An educator is 16 or older | s. 1 |

"Educator" is what Alaga calls a primary staff member. The supervisor is counted apart, and other staff,
such as a cook, need only the record check.

### A9. Not checked

Overnight care, from 12:01 to 5:00 AM, goes by the rest ratios (the province's 2021 summary). Alaga has no
hours of its own for it: a room's rest period or the naps logged cover it.

## 2. The 20 situations

"Alone" is one educator who counts. The centre is open from 6:30 AM to 5:30 PM, with a rest period
from 12:30 to 2:30 PM.

| # | Situation | Expected |
| --- | --- | --- |
| 1 | 3 babies under 12 months, 1 staff, 10:30 AM | Allowed |
| 2 | 4 babies, 1 staff | Not allowed: needs 2 (A1) |
| 3 | 7 babies, 3 staff | Not allowed: at most 6 in a group (A1) |
| 4 | 8 children of 12 to 18 months, 2 staff | Allowed |
| 5 | 9 children of 12 to 18 months, 3 staff | Not allowed: at most 8 in a group (A1) |
| 6 | 12 two-year-olds, 2 staff | Allowed |
| 7 | 16 three-year-olds, 2 staff | Allowed |
| 8 | 20 four-year-olds, 2 staff | Allowed |
| 9 | 6 babies at rest, alone, 1:00 PM | Allowed: 1:6 (A3) |
| 10 | 12 two-year-olds at rest, alone | Allowed: 1:12 (A3) |
| 11 | 16 three-year-olds at rest, alone | Allowed: 1:16 (A3) |
| 12 | 20 four-year-olds at rest, alone | Allowed: 1:20 (A3) |
| 13 | 12 two-year-olds, alone, 7:00 AM | Not allowed: no lower ratio at arrival (A1) |
| 14 | 16 three-year-olds, alone, 5:00 PM | Not allowed: no lower ratio at departure (A1) |
| 15 | 5 two-year-olds and 8 three-year-olds, 2 staff | Allowed: most are three, so 1:8 (A4) |
| 16 | 8 two-year-olds and 5 three-year-olds, 2 staff | Not allowed: most are two, so 1:6 and at most 12 (A4) |
| 17 | 4 three-year-olds and 9 four-year-olds, 2 staff | Allowed: most are four, so 1:10 (A4) |
| 18 | The daycare needs 6 full-time staff; the supervisor has been in a room for 6 hours | The supervisor counts (A2) |
| 19 | The daycare needs 7 full-time staff | The supervisor doesn't count (A2) |
| 20 | 7 children in the building, 1 staff member | Not allowed: needs 2 adult staff members (A6) |

The same tests hold each rule's edges: tied groups, three ages with no majority, the minutes around
8:30 AM and 4:30 PM, a child who gets up, and who counts in each program.

## 3. Choices for the director to confirm

Each is Alaga's reading where the rules are silent. Where there was a stricter reading that a centre
can live with, Alaga took it.

1. **Three ages, none more than half** (A4): the youngest child's ratio applies. The regulation says
   "majority" and the handbook only settles a tie between two.
2. **One child up at rest** (A3): the whole room goes back to its full ratio. The YMCA of Northern
   Alberta's [rest expectations](https://ymcanab.ca/sites/default/files/2022-08/Rest_Nap%20Expectations-June-2021.pdf)
   (June 2021) are close to that: "Relaxed ratios cannot apply until all the children are resting or
   engaged in a quiet activity." Alaga is stricter for a child who woke and stays quietly in bed, since
   it goes by the end of the nap.
3. **Rest without a nap logged** (A3): during the room's set rest period, a child with no nap logged is
   taken to be resting. Outside it, every child needs one.
4. **The two infant groups** (A5): Alaga keeps children under 12 months and those of 12 to 18 months
   apart from each other too, since a group with both is a combined group with an infant in it.
5. **Three or more infants** (A5): the regulation speaks of the infants a centre provides daycare to, the
   handbook of the ones it is licensed for. Alaga uses the larger.
6. **Preschool care's mixed ages** (A4): the youngest child's ratio.
7. **The supervisor at drop-off and pick-up** (A2): with 7 or more full-time staff needed, should the
   tablet let the supervisor be marked as counting, with the reason?
8. **Two adults** (A6): counted for the whole building, not program by program.
9. **1 in 3, 1 in 4 and 1 in 2** (A7, A8): rounded up, so 4 educators in daycare need 2 at Level 2, and 5
   need 3 with first aid.
10. **Who is counted for first aid** (A8): 1 in 2 of the educators, leaving the supervisor out of both
    numbers.
11. **When the next record check is due** (A8): three years after the last one. A check brought in during
    the first 8 weeks counts from the first day instead, which is the earlier of the two readings.
12. **A record check for someone under 18** (A8): asked for by their 18th birthday, or after 8 weeks if
    that is later. The regulation's rule is written for adults and for someone new.
13. **Being alone** (A7): the tablet's note goes by the record only during someone's first 6 months.
    After that, a missing record is more likely one that nobody typed in, and the Staff page flags it.

## 4. What Alaga doesn't know

- **Who is under 18**, unless the Staff page has the day they turn 18. Without it, someone is taken to be
  an adult.
- **Who is in the building without a room** (A7). The tablet can't check that the supervisor, a first aider
  or an under-18's supervisor is there, so only the schedule does.
- **Volunteers whose main duty is childcare.** The handbook lets a volunteer be a primary staff member.
  Record such a person as an employee in Alaga; its "volunteer" never counts, except a parent in preschool
  care.
- **An exemption** for infants in mixed groups (A5), for the staff rules (s. 31), or for the record checks of
  parent volunteers in preschool care (s. 25(2.1)). There is nowhere to record one yet, so a centre that has
  one sees the warning anyway.
- **A cook or office worker in the building.** The tablet counts the people signed in to a room. The
  schedule check does count them.
- **The minutes of a transfer.** Moving children between rooms changes the groups at once.

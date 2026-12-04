# Ratio specification

Dec 4, 2026. The rules the live ratio guard in Milestone 1.2 must follow (audit H3), with the
source of each. Every rule here becomes a unit test in 1.2; the examples at the end are those
tests.

**Status: for the advisor's review.** The sources are the Ministry's *Child Care Centre Licensing
Manual*, Part 3, and O. Reg. 137/15. The regulation's Schedules 1 and 4 couldn't be read on e-Laws
on Dec 4, 2026 (the page cuts off at section 61), so every value from them is taken from the
manual and marked UNVERIFIED. Interpretations Claude made are marked **Interpretation**: the
advisor should confirm or correct each one.

Sources:

- [Licensing manual, Part 3: Ratios and group size](https://www.ontario.ca/document/child-care-centre-licensing-manual/part-3-ratios-and-group-size) ("the manual")
- [O. Reg. 137/15](https://www.ontario.ca/laws/regulation/150137), sections 7, 8, 8.1, 10, 11 and Schedules 1 and 4

## 1. What the guard knows

For each room (an age group or a family age group), at any moment:

- the children checked in to it, with each child's date of birth;
- the staff signed in to it, with each person's kind (employee, supervisor, student who is an
  employee, student or volunteer who isn't, resource consultant) and whether they are qualified;
- whether the group is outdoors;
- the centre's opening and closing time that day, whether it runs six hours or more, whether it
  is a 24-hour centre, and the room's rest period if one is set;
- the rule pack in force that day.

And for the whole centre: every child and adult on the premises.

## 2. Rules

### R1. Staff required

Required staff = the children present × the ratio's staff ÷ the ratio's children, rounded **up**.
For infants (3 staff to 10 children), 4 infants need 2 staff.

Source: s. 8(1) and Schedule 1, column 3 (UNVERIFIED, from the manual's table). Checked against
the manual's quick reference: infants 1 to 3 need 1 staff, 4 to 6 need 2, 7 to 10 need 3.

| Age group | Ratio (staff : children) | Maximum group |
| --- | --- | --- |
| Infant | 3 : 10 | 10 |
| Toddler | 1 : 5 | 15 |
| Preschool | 1 : 8 | 24 |
| Kindergarten | 1 : 13 | 26 |
| Primary/junior school age | 1 : 15 | 30 |
| Junior school age | 1 : 20 | 20 |

These are the values already in the 2015 rule pack (`OntarioRules.Ratios2015`). The age range of
each group is also in that pack; the manual doesn't state all of them in full, so they stay
UNVERIFIED.

### R2. Maximum group size

A room never holds more children than its age group's maximum (s. 8(1), Schedule 1, column 4,
UNVERIFIED). The guard counts children checked in; the setup screens already warn when a room's
licensed capacity is above the maximum.

### R3. Who counts toward the ratio

Counts: employees in the room, including the supervisor within R4's limits, students who are
employees doing a placement at their own workplace (since January 1, 2024), and duty parents
standing in for an employee in a co-operative.

Doesn't count: volunteers and students who aren't employees (s. 11), and resource consultants
(s. 10). A child may never be left alone with a volunteer or a student who isn't an employee
(s. 11(1)). The guard flags a room where every adult signed in is one of those.

Staff count only in the room they are signed in to (audit H3: the guard needs staff presence,
added in 1.2).

### R4. The supervisor

Whether the centre's supervisor counts depends on how many full-time staff the centre needs
(s. 8(5)):

| Full-time staff needed | The supervisor counts |
| --- | --- |
| Fewer than 5 | All day |
| 5 or 6 | No more than half the day |
| 7 or more | Never |

**Interpretation:** "needed" is worked out from each room's licensed capacity and its ratio
(R1), added up across the centre. "Half the day" is half of that day's opening hours, tracked from
the supervisor's sign-ins to rooms.

### R5. Reduced ratios

A room may run below its ratio only in these windows (s. 8(4)):

| Program | Arrival | Departure | Rest period |
| --- | --- | --- | --- |
| Six hours a day or more | First 90 minutes after opening | Last 60 minutes before closing | Up to 2 hours, toddler and preschool groups only |
| Under six hours a day | First 30 minutes | Last 30 minutes | None set |
| 24-hour centre | None | None | Rest periods only |

Never for infants, family age groups or junior school age groups, and never outdoors, whatever
the time.

How far it may drop: no lower than two-thirds of the required staff. The manual gives the lowest
reduced ratios as toddler 1:8, preschool 1:12, kindergarten 1:20 and primary/junior school age
1:23 (UNVERIFIED). Those are stored as data in the rule pack, not worked out in code.

**Interpretation:** the rest period is set per room by the director (start time and length, at
most 2 hours), and opening and closing times are the centre's, in its time zone, as local times.

The manual's rest-period line also mentions "family groups with children age 2 to 5 years",
while the same page says reduced ratios are never allowed for family age groups. Until the
advisor settles it, the guard never reduces a family age group.

### R6. Minimum adults on the premises

Whatever the rooms' ratios, the centre must have (s. 8(6)):

- for children who aren't infants: 1 adult when 5 or fewer are present, 2 when 6 or more;
- for infants: 1 adult when 3 or fewer are present, 2 when 4 or more.

These adults may be staff who don't count toward a ratio, such as a cook, and the rule holds
during reduced ratios too.

**Interpretation:** the centre needs whichever of the two numbers is larger.

### R7. Qualified staff

At least one qualified person (or one the Ministry director approved) is employed for each age
group, and each preschool group with 17 or more children enrolled needs at least two
(the manual, from Schedule 1's last column, UNVERIFIED).

The rule pack stores the share of staff who must be qualified (`RatioRule.QualifiedStaff` of
`QualifiedStaffOf`, merged in #14). **Interpretation:** qualified staff needed = staff required at
the room's enrolment × that share, rounded **down**, and never fewer than 1. That gives the
manual's two cases: a preschool group of 17 needs 3 staff, so 2 qualified; a group of 16 needs 2
staff, so 1.

The manual says "employed for", not "present", so this is a staffing check on the office
screens, not a live warning. The live guard shows how many qualified staff are in the room, but
doesn't alarm on it.

### R8. Mixed ages

A group may include some younger children only with the Ministry director's approval (s. 8(2),
(3)). The director records that approval on the room, with its reference. Limits, from the
manual:

| Group | Younger children allowed | Up to (at the maximum group) |
| --- | --- | --- |
| Toddler | Infants, up to 20% | 3 of 15 |
| Preschool | A younger category, up to 20% | 5 of 24 |
| Kindergarten | Children turning 3 that year, up to 25%, if care starts on or after the first school day | 7 of 26 |
| Primary/junior school age | Kindergarten age, up to 25% | 8 of 30 |
| Junior school age | Ages 7 to 9, up to 25% | 5 of 20 |

The share is of the room's licensed capacity, and X.5 or higher rounds up (the manual's example:
a toddler room licensed for 13 may hold 3 infants, since 20% of 13 is 2.6). Past the limit, the
youngest child's age group sets the ratio and maximum for the whole room (s. 7(2)).

Corrected Dec 4, 2026, while building the guard: this section first said the share is of the
children in the group. Re-reading the manual, the limit is "up to 20% of the licensed capacity",
while the sentence on what happens past it speaks of "the children in the toddler age group". The
guard uses the licensed capacity, as the manual's example does (question 8).

**Interpretation:** the kindergarten limit's conditions (children turning 3 that year, care from
the first day of school) aren't checked: the guard knows each child's age, not the school
calendar. Any child younger than the group's lowest age counts as a younger child. Of the age
groups whose ranges hold a child's age, the one that starts latest is the child's (a 50-month-old
is kindergarten age in a primary/junior room).

### R9. Family age groups

A family age group follows Schedule 4, not Schedule 1 (s. 8.1). From the manual (UNVERIFIED; the
manual doesn't reproduce Schedule 4's table):

- at most 15 children, of whom at most 6 are younger than 24 months;
- 6 or fewer children, with no more than 3 under 24 months: at least 1 staff;
- 6 or more children: at least 2 staff;
- more than 10 children with one or more under 12 months: at least 3 staff;
- qualified: at least 1 when fewer than 3 staff are required, at least 2 when 3 or more are;
- reduced ratios: never.

The manual's first two staffing lines overlap at exactly 6 children. **Interpretation:** at 6
children, 1 staff is enough only if no more than 3 are under 24 months; otherwise 2.

### R10. Everywhere, all the time

Ratios hold at all times, including off the premises, for example on a field trip (the manual,
s. 8). A room that leaves the building keeps its ratio, and the guard counts the children and
staff signed out to the trip as that room.

## 3. What the guard shows

For each room, one of three states, with the rule it comes from:

- **OK**: within the ratio, the group maximum, and R6.
- **At the limit**: one more child would break R1 or R2. Shown before it happens, so an educator
  can call for help.
- **Over**: a rule is broken now. It names the rule ("Toddler room needs 2 staff for 6 children;
  1 signed in. O. Reg. 137/15, s. 8(1)") and stays in the room's ratio history.

During a reduced-ratio window the room says so, with the window's end time. Ratio history is
kept from the attendance events, so it can be shown to an inspector later (Milestone 3.6).

## 4. Examples for the unit tests in 1.2

| # | Situation | Expected |
| --- | --- | --- |
| 1 | Toddler room, 1 educator, 5 children, 11:00 | OK, at the limit |
| 2 | Same, 6th child checks in | Over: needs 2 staff (R1) |
| 3 | Toddler room, 1 educator, 8 children, 7:15, program opens 7:00, runs 11 hours | OK: reduced ratio until 8:30 (R5) |
| 4 | Same as 3 at 8:31 | Over (R1) |
| 5 | Infant room, 1 educator, 4 infants, 7:15, program opens 7:00 | Over: infants never reduced (R5) |
| 6 | Toddler room, 1 educator, 8 children, 7:15, outdoors | Over: never reduced outdoors (R5) |
| 7 | Preschool, 2 educators, 17 enrolled, 1 qualified | Staffing check: needs 2 qualified (R7) |
| 8 | Preschool, 2 educators, 16 enrolled, 1 qualified | Staffing check OK (R7) |
| 9 | Toddler room, 1 educator and 1 volunteer, 6 children | Over: the volunteer doesn't count (R3) |
| 10 | Infant room, 7 infants, 3 educators | OK (R1) |
| 11 | Toddler room with approval, 13 children of whom 3 infants, 3 educators | OK as toddlers (R8) |
| 12 | Same without approval | Over: infants in a toddler room need the director's approval (R8) |
| 13 | Toddler room with approval, 13 children of whom 4 infants | Infant rules for the whole room: needs 4 staff, maximum 10 (R8) |
| 14 | Centre with 3 children present and only 1 adult on site | OK (R6) |
| 15 | Centre with 6 non-infant children present and only 1 adult on site | Over: needs 2 adults (R6) |
| 16 | Junior school age room, 1 educator, 21 children, 7:15 | Over: group maximum 20 and never reduced (R2, R5) |
| 17 | Program of 5 hours opening at 12:00, toddler room, 1 educator, 8 children at 12:20 | OK: reduced for the first 30 minutes (R5) |
| 18 | Same at 12:31 | Over (R1) |

## 5. Questions for the advisor

1. Schedules 1 and 4: confirm every value in R1, R2, R5, R7 and R9 against the regulation text.
2. R4: how is "full-time staff needed" counted, and how is "half the day" measured?
3. R5: may a family age group with children aged 2 to 5 use a reduced ratio during rest?
4. R6: when infants and older children are both present, is the requirement the larger of the
   two, or are they added?
5. R7: is the qualified share a live requirement or a staffing one?
6. R9: the staffing lines at exactly 6 children.
7. Does the January 1, 2027 amendment (supervision and counting policy) change any of this?
8. R8: is the mixed-age limit a share of the room's licensed capacity (as the manual's example
   works it) or of the children present (as its next sentence reads)?

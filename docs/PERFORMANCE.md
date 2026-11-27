# Performance management: goals, KPIs and appraisals

How the Performance module works, and why it is built this way. It follows what established HR
systems (Zoho People, greytHR, Lattice, 15Five, SuccessFactors-style suites) and HR practice
(SHRM/SPHR material, the balanced scorecard, behaviourally anchored rating scales) agree on, adapted
to how companies in Pakistan usually run appraisals: one annual cycle, a 5-point scale, and a
rating-linked increment.

## The pieces

| Piece | What it is | Who keeps it |
|---|---|---|
| **Rating scale** | Five levels (Outstanding … Unsatisfactory), each with a description, the overall score it starts at, the KPI achievement that earns it, and a suggested increment % | HR |
| **KPI library** | Reusable measures: name, unit (%, number, amount, days), direction (higher or lower is better), a default target and a balanced-scorecard perspective (Financial, Customer, Process, People & learning) | HR |
| **Competency library** | Behaviours rated in every appraisal (Integrity, Teamwork, Customer focus…), each with behavioural indicators, grouped as Core, Functional or Leadership | HR |
| **Appraisal forms (templates)** | What a review rates and how it adds up: e.g. 70% goals and KPIs + 30% competencies, which competencies with which weights, whether there is a self-review and a second-level review | HR |
| **Company and department goals** | The top of the cascade: what the company wants this year, broken into department goals | HR, department heads |
| **Employee goals** | Each person's SMART goals and KPI targets for the period, with weights adding to 100%, each optionally aligned to a department or company goal | Employee proposes, manager agrees |
| **Progress check-ins** | Dated updates on a goal: the actual so far, status (on track, at risk, behind) and a comment, so the year-end review isn't from memory | Employee, manager |
| **Feedback** | Praise or suggestions any time of year, from anyone, or a private note from the manager. Shown to the reviewer at appraisal time | Everyone |
| **Review cycles** | One appraisal round: period, who's in it, which form, stage deadlines | HR |
| **Appraisals** | One person's review in a cycle, moving through the stages below | Employee, manager, HR |
| **Peer feedback (360°)** | Optional input the manager asks colleagues for during a review | Colleagues |
| **Improvement plans (PIP)** | For someone below expectations: the issue, measurable objectives, support, review dates and an outcome | Manager, HR |

## One appraisal, start to finish

1. **Goal setting.** HR opens the cycle. Each employee agrees goals with their manager (or HR loads them), with weights that add to 100%.
2. **Self-review.** The employee rates each goal and competency 1–5, enters actuals against KPI targets and writes about their achievements, challenges and training needs.
3. **Manager review.** The line manager sees the self-review, goal check-ins, feedback received in the period and any peer feedback, and rates every item. KPI goals suggest a rating from the achievement % (the manager can override, with a comment). The manager adds strengths, areas to improve, a development plan, an assessment of potential, and recommendations (increment, promotion, PIP, or confirmation for a probation review).
4. **Second-level review** (optional, per form). The manager's manager reviews and can comment or send it back.
5. **HR calibration.** HR sees the rating distribution for the cycle against a guideline distribution, per department, and the 9-box grid (performance × potential). HR can adjust a final rating, but must give a reason, which is recorded. This is guidance, not forced ranking: the research is clear that hard quotas hurt teamwork and fairness.
6. **Release.** HR releases results. Each employee sees their final rating and comments.
7. **Acknowledgement.** The employee acknowledges, agreeing or recording their disagreement in writing. Disagreement is visible to HR.
8. **Increments.** HR applies the agreed increments in one step. Each becomes a dated salary revision through the normal salary rules, so payroll picks it up and the employee's service history shows it.

## How scores add up

- Every goal and competency is rated on the 1–5 scale.
- **KPI goals** with a target suggest a rating from achievement:
  - higher is better: `actual ÷ target`
  - lower is better (e.g. claim settlement days): `target ÷ actual`
  - achievement is capped at 150% so one runaway number can't carry a review.
  The rating suggested is the highest level whose "KPI achievement from" the result reaches (defaults: 110% → 5, 100% → 4, 90% → 3, 75% → 2, else 1).
- **Goals score** = weighted average of goal ratings (by goal weight).
- **Competencies score** = weighted average of competency ratings (by competency weight on the form).
- **Overall score** = goals score × goals weight + competencies score × competencies weight, e.g. 70/30.
- **Overall rating** = the highest level whose "score from" the overall score reaches (defaults 4.5, 3.5, 2.5, 1.5, 0).

## Rating scale (default, editable)

| Level | Name | Means | Score from | KPI achievement from | Suggested increment |
|---|---|---|---|---|---|
| 5 | Outstanding | Far exceeded every objective; a role model | 4.5 | 110% | 12% |
| 4 | Exceeds expectations | Exceeded most objectives | 3.5 | 100% | 9% |
| 3 | Meets expectations | Achieved objectives; solid, reliable | 2.5 | 90% | 6% |
| 2 | Needs improvement | Missed some objectives; development needed | 1.5 | 75% | 3% |
| 1 | Unsatisfactory | Missed most objectives; an improvement plan is needed | 0 | 0% | 0% |

The suggested increments are a starting point (Pakistani settlements such as Shell's 10/9/8% of basic
are in the same range); HR changes them per company, and can still set any increment per person.

## Starter library

**Load starter library** on the Performance setup page adds a ready set the company can edit:
eight core competencies with behavioural indicators, two leadership competencies, about thirty KPIs
across Underwriting, Claims, Sales & business development, Finance, HR, IT and Administration
(insurance-relevant, since that is the first customer), and two forms: *Staff* (70% goals, 30%
competencies) and *Managers* (60/40, with leadership competencies and a second-level review).

## Who can do what

| Permission | Allows |
|---|---|
| Performance: View | See every appraisal, goal and plan (within the user's data access) |
| Performance: Manage | Setup (scale, KPIs, competencies, forms), cycles, company/department goals, any employee's goals, improvement plans |
| Performance: Approve | Calibrate, adjust final ratings, release results, apply increments (also needs Salaries: Manage) |

Line managers need no permission: like leave approvals, they act for their direct reports (from
*Reports to*). Second-level reviewers are their managers. Employees see only their own goals,
reviews and feedback addressed to them, and never private manager notes.

## In the app

From version 1.2 the SGI HRMS app does the employee's and the manager's part: goals and progress,
the self-review, the manager's and second-level reviews, the released result and its
acknowledgement, feedback and peer feedback. Each step also arrives as a push notification that
opens the right screen. HR's setup, cycles, calibration, increments and improvement plans are on
the web.

## Sources

- Cycle structure, review types, calibration grids: vendor documentation from [Pitch N Hire](https://www.pitchnhire.com/hrms/features/performance-reviews), [Mewayz](https://mewayz.com/modules/performance-reviews), [Zoho People](https://www.zoho.com/people/performance-appraisal.html), [greytHR](https://www.greythr.com/help-admin/performance-management/performance-management-system-guide).
- KPIs vs OKRs vs SMART goals, calibration and BARS: [SPHR study guide 7.1](https://open-exam-prep.com/study-guides/sphr/ch7/strategic-performance-management-systems), [Definite: OKR vs KPI vs balanced scorecard](https://www.definite.app/blog/okr-vs-kpi-vs-balanced-scorecard).
- Forced distribution's costs: [Deel](https://www.deel.com/blog/bell-curve-performance-appraisal/), [Eddy](https://eddy.com/hr-encyclopedia/bell-curve-performance-management/).
- KPI achievement formulas and capping: [Microsoft PerformancePoint scoring](https://learn.microsoft.com/en-us/archive/blogs/performancepoint/scoring-algorithm-used-in-performancepoint-scorecards), [Prism ERP achievement %](https://docs.prismerp.net/sales/target-achievement/achievement-percentage).
- Merit matrices: [Figures](https://figures.hr/post/what-is-a-merit-matrix-definition-pros-and-cons), [Workleap](https://workleap.com/blog/3-merit-matrix-types-and-choosing-the-right-one).
- 9-box grid: [AIHR](https://www.aihr.com/blog/9-box-grid/).
- Competencies with behavioural indicators: [Mississippi State University](https://www.hrm.msstate.edu/sites/www.hrm.msstate.edu/files/2025-02/PA%20Competencies_02192025.pdf), [Washington State OFM](https://ofm.wa.gov/sites/default/files/public/shr/HRleaddev/governnance/eocc/CompetencyExamples.pdf).
- Goal cascading: [Hyring glossary](https://hyring.com/free-hr-toolkit/hr-glossary/goal-cascading), [Kent State](https://www.kent.edu/node/591471).
- Improvement plans: [Lattice](https://lattice.com/platform/performance/pips), [15Five](https://success.15five.com/hc/en-us/articles/50988601557147), [Qandle](https://www.qandle.com/blog/?p=8113).
- Insurance KPIs: [Plecto](https://www.plecto.com/blog/insurance/insurance-kpis), [KPI Institute](https://marketplace.kpiinstitute.org/top-25-insurance-kpis-of-2010.html).
- Pakistani practice: [Shell Pakistan settlement 2015](https://wageindicator.org/en-pk/work-in-pakistan/collective-bargaining-agreement/memorandum-of-settlement-between-shell-pakistan-limited-and-shell-employees-union---2015), [Unilever Pakistan settlement 2012](https://wageindicator.org/en-pk/work-in-pakistan/collective-bargaining-agreement/memorandum-of-settlement-between-unilever-pakistan-limited-and-unilever-employees-federation-of-pakistan---2012).

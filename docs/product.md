# Product brief

Alfred is a personal assistant for the owner. Its daily overview should answer “What happened today?” across four areas, with a way to inspect the records behind each summary.

| Area | Question | Candidate records |
| --- | --- | --- |
| Calendar | What is coming up? | Events, start and end times, time zones |
| Finances | Where did my money go? | Accounts, transactions, currencies, categories |
| Car | Which trips did I take? | GPS device observations, trips, distances |
| Training | When did I train and what did I lift? | Sessions, exercises, sets, reps and loads |

## Suggested first issue for discussion

Log a workout manually, then reopen the day to see the saved sets and the last load used for each exercise. This exercises the full path from browser to database without requiring a third-party account. Keep the other areas on synthetic data during design review.

## Decisions for the owner

1. Which information belongs on the first screen, and which details should stay hidden until opened?
2. Which area should become the first working feature?
3. Which calendar provider, financial export format and GPS device or service should be supported first?
4. Which language, time zone, currency and units should the interface default to?
5. How long should raw GPS observations be kept once a trip has been calculated?

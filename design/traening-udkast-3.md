# Træning-udkast 3

Design for the Træning section in `design/index.html`. Mockup only. The goal is to follow progress in the strength exercises, on a phone in the gym.

## Decided by the owner

- One tick per exercise.
- The weight is a target weight. In the gym the weight used is prefilled from the template and can be changed to any value. A change also updates the template.
- The target (weight, repetitions, sets) can be changed from the exercise in the gym view and applies from the next session. Example: aim for 3 × 10 at 20 kg; when reached, raise the weight and aim for 6, then 8, then 10. Alfred never suggests an increase.
- What a session recorded stays when the target changes later.
- Repetitions done are recorded, prefilled with the target. Fewer do not change the target.
- Templates are sorted alphabetically. None is suggested.
- The owner can add own exercises.
- Unilateral exercises are weighed per hand, arm or leg, all others in total.
- No pictures or drawings for now, and no muscle lines.
- Repetitions are recorded per set, without a visible heading above them.
- Every exercise can be edited; only own exercises can be deleted (changed 28-12-2026). Deleting asks first and keeps recorded sessions and progression.
- Numbers can be changed with plus and minus buttons on every screen size, and with arrow up and down.
- "kg" stands right after every weight value.
- The gym view is a carousel that shows the previous and next exercise.

## Chosen in the mockup, open to change

- Skift mål never changes the running session, and a weight typed after it does not replace the new target.
- Dumbbell shoulder press counts as per hand.
- Deleting an exercise removes it from the templates that use it. Planned sessions keep it.
- Whether an exercise is per hand, arm or leg is locked once it is trained, so recorded weights keep their meaning.
- Weight steps 2,5 kg, repetitions and sets 1.
- On phones the gym view hides the side menu to make room. "← Alle pas" leads back.

# News-model evaluator

Evaluates the news readers on the annotated development sets and runs the `wi07` gate checks.

- `FamilyComparison.FamilyDraws` reproduces NumPy `default_rng(437).integers(n)`: the initial state and increment come from `bit_generator.state['state']`, the multiplier is PCG64's constant, and each 64-bit word is used low 32 bits first.

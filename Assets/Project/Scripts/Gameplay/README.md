                ┌──────────────────────────┐
                │   IngredientSpawner      │
                │──────────────────────────│
                │ + SpawnIngredient()      │
                │ + ClearCurrentIngredient │
                └────────────┬─────────────┘
                             │
                             │ creates
                             ▼
                ┌──────────────────────────┐
                │       Ingredient         │
                │──────────────────────────│
                │ + SetSpawner()           │
                │ + NotifyConsumed()       │
                └────────────┬─────────────┘
                             │
                             │ trigger enter
                             ▼
                ┌──────────────────────────┐
                │        PotCooker         │
                │──────────────────────────│
                │ - currentIngredientCount │
                │ - state (PotState)       │
                │ - currentRecipe          │
                │──────────────────────────│
                │ + OnTriggerEnter()       │
                │ + CookingRoutine()       │
                │ + SpawnCookedFood()      │
                │ + ResetPot()             │
                └───────┬───────────┬──────┘
                        │           │
                        │ uses      │ uses
                        ▼           ▼
          ┌──────────────────┐   ┌──────────────────┐
          │    RecipeData    │   │    PotVisual     │
          │──────────────────│   │──────────────────│
          │ requiredTag      │   │ UpdateVisual()   │
          │ requiredAmount   │   │ (color change)   │
          │ cookTime         │   └──────────────────┘
          │ cookedPrefab     │
          └──────────────────┘

                ┌──────────────────┐
                │     PotState     │
                │──────────────────│
                │ Idle             │
                │ Cooking          │
                │ Cooked           │
                └──────────────────┘
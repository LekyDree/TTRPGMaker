# TTRPG Builder

## What's here so far

This is the very start of the backend. Right now, the **formula engine is
fully built and tested** - everything else is just empty project skeletons
waiting for the next steps.

```
TTRPGMaker.sln
src/
  TTRPGMaker.Domain/      - Shared types used across the whole backend
  TTRPGMaker.Formulas/    - The formula language: lexer, parser, evaluator
  TTRPGMaker.Data/        - (empty - EF Core DbContext + entities go here next)
  TTRPGMaker.Api/         - (default ASP.NET Core template - controllers go here later)
tests/
  TTRPGMaker.Tests/        - xunit tests (currently just for the formula engine)
playground/
  Scratch/                   - A throwaway console app for quickly trying things out
```

## Prerequisites

- **.NET 8 SDK** - https://dotnet.microsoft.com/download
- (Not needed yet, but coming soon) **PostgreSQL** - for the Data project

## Building and testing

From the repo root:

```bash
dotnet restore
dotnet build
```

The first `dotnet restore` will need internet access to download NuGet
packages (EF Core, Npgsql, JWT auth, xunit, etc.) - this should just work
on a normal machine.

To run the formula engine's test suite:

```bash
dotnet test
```

This runs all the tests in `tests/TTRPGMaker.Tests/Formulas/`:

- `LexerAndParserTests.cs` - checks that formulas tokenize and parse into
  the correct tree shapes, including operator precedence, nested
  if/else-if, and friendly syntax error messages.
- `EvaluatorTests.cs` - checks that formulas evaluate to the correct
  values, that `this` resolves correctly, that type mismatches and typos
  produce the friendly "did you mean" errors we designed, and so on.
- `DependencyExtractorTests.cs` - checks that every `Ability.Attribute`
  reference inside a formula (including ones buried in `if` branches) gets
  found correctly.

## Playing with formulas directly

`playground/Scratch` is a small console app referencing the Formulas
project, useful for quickly trying out a formula without writing a test.
Run it with:

```bash
dotnet run --project playground/Scratch/Scratch.csproj
```

Feel free to edit `playground/Scratch/Program.cs` freely - it's just a
scratchpad, not part of the real application.

## A tour of the formula engine (`src/TTRPGMaker.Formulas`)

The formula engine turns a string like `floor((Strength.Score - 10) / 2)`
into a computed value. It works in three stages, matching the plan we
discussed:

1. **Lexer** (`Token.cs`, `Lexer.cs`) - turns the raw string into a flat
   list of tokens (numbers, strings, identifiers, operators, keywords like
   `if`/`then`/`else`/`and`/`or`/`not`).

2. **Parser** (`AstNode.cs`, `Parser.cs`) - turns the token list into a
   tree (the AST) that captures operator precedence and structure. This is
   a hand-written recursive-descent parser - one method per precedence
   level, from `or` (loosest) down to function calls and parentheses
   (tightest).

3. **Evaluator** (`Evaluator.cs`) - walks the tree and computes a result.
   It needs to look up other attributes' values, which it does through the
   `IFormulaContext` interface (`IFormulaContext.cs`) - this keeps the
   formula engine completely independent of the database. The real app
   will have an implementation backed by a character's data;
   `SimpleFormulaContext.cs` is a dictionary-backed one used for tests.

Two supporting pieces:

- `FormulaValue.cs` - the runtime value type (a value is always a Number,
  Text, or Boolean - "Enum" attributes are just Text values checked against
  an allowed list).
- `NameSuggester.cs` - the "did you mean 'Strength'?" typo-correction logic
  (Levenshtein distance).
- `FormulaException.cs` - the error type used for every formula problem,
  always with a plain-English message and a position in the formula.
- `DependencyExtractor.cs` - walks a formula's AST and lists every
  `Ability.Attribute` reference it contains. This is what will populate the
  `AttributeDependencies` table so we only recompute what actually changed.

## What's next

Per our build order: entity models + EF Core DbContext (`TTRPGMaker.Data`),
then auth, then the ability/attribute CRUD endpoints, then wiring the
formula engine into a real dependency-graph resolution service.

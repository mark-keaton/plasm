Feature: Boards throws UsageException for its own mistakes and UnavailableException for the database's
  As Plasm.CSharp's Outcome does, Kanban's Boards and CardQueries tell an
  outage from a bug (Kanban.Data.Failures): the database's own failure, or a
  stored row the model cannot read, is UnavailableException, which a host
  retries or reports as the database's; a query Plasm cannot translate, one
  expected to match a row that matched several, a transaction misused, or one
  stopped in a way its answer does not expect, is UsageException, a mistake
  in the data layer's code. The host's stale-card job logs the one as a
  warning and the other as an error, and goes on either way.

  Scenario Outline: A read that fails with <failure> throws <exception>
    When a read of "the cards" fails with <failure>
    Then it throws <exception>, saying "the cards: "

    Examples:
      | failure                         | exception            |
      | a query Plasm cannot translate  | UsageException       |
      | more than one row               | UsageException       |
      | the database's failure          | UnavailableException |
      | a row the model cannot read     | UnavailableException |

  Scenario Outline: A transaction stopped with <failure> throws <exception>
    When sending cards back stops with <failure>
    Then it throws <exception>, saying "Sending cards back stopped"

    Examples:
      | failure                         | exception            |
      | a query Plasm cannot translate  | UsageException       |
      | a misused transaction           | UsageException       |
      | a stale copy, which it expects none of | UsageException |
      | the database's failure          | UnavailableException |

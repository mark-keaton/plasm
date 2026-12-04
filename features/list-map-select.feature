# Executable acceptance specification (Reqnroll): a select maps a list a
# record owns or links. Written before the implementation (RealWorld's article
# list: `a.Tags |> List.map (fun t -> t.Name)` could not be translated).
@implemented
Feature: A select can map a list its record owns or links
  As a developer selecting a record's list without its whole records
  I want to write `c.Tags |> List.map (fun t -> t.Name)` in a select
  So that the projection carries just what it shows

  A list the record owns or links is loaded as it always is, one more command
  for every row at once; a List.map over it in a select runs after the load,
  in memory, over each row's list. The function reads the element's fields
  and builds values from them: records, tuples, unions, options and lists,
  arithmetic, conversions and a string's methods. A function that calls
  anything else (a file, the database) is refused when the query is
  translated, naming the call. Explain shows the load, and that the map runs
  in memory after it. A grouped query asking for the list is refused as
  before.

  Background:
    Given a configured relational database
    And tags "urgent", "docs" and "bug", and cards, linked through card_tags
    And a card linked to "urgent" and "docs"

  Scenario: Each card's title with its tags' names
    When I read each card's title with its tags' names
    Then the card's tag names are "docs" and "urgent"
    And Explain lists the load "Tags", mapped in memory after it

  Scenario: A map builds a value of each tag
    When I read each card's tags as values with upper-case names
    Then the card's tags' upper-case names are "DOCS" and "URGENT"

  Scenario Outline: A map that <does> is refused, naming the call
    When I explain a select of each card's tags mapped by a function that <does>
    Then the select is refused, naming "<call>"

    Examples:
      | does                | call                    |
      | reads a file        | calls File.ReadAllText  |
      | reads the database  | calls Repo.Count        |

  Scenario: A map building an anonymous record with a field of a value type is refused, saying what to build instead
    When I explain a select of each card's tags mapped to an anonymous record with a bool field
    Then the select is refused, naming "an anonymous record with a field of a value type (Boolean), which a native binary may have no code to make: build a record type of your own, or give the anonymous record reference-type fields"

  Scenario: A grouped query asking for the mapped list is refused as before
    When I explain a grouped select of each title's tags' names
    Then the select is refused, naming "'Tags' cannot be projected on its own"

# Executable acceptance specification (Reqnroll): count (plasm { ... }), a
# correlated count beside exists. Written before the implementation
# (RealWorld's article list: favoritesCount took a second, grouped query).
@implemented
Feature: A query can count what another query finds, in the same command
  As a developer listing records with how many of something each has
  I want count (plasm { ... }) beside exists
  So that the list is one command, not a second grouped query

  `count (plasm { for f in tableOf<Favorite> do where (f.Id.Article = a.Id) })`
  is how many rows the inner query finds for the outer row: a correlated
  (SELECT COUNT(*) ...) in the same command, an int64, zero when it finds
  none. It is written where a value is: in select, where and orderBy. As for
  exists, the inner query may read the outer row and cannot page, order, join
  or group. It counts only: no sum or average.

  Background:
    Given a configured relational database
    And the favourites' tables, with comments, made by Ddl
    And the article "Plasm"
    And the article "Fable"
    And Ada favourites "Plasm"
    And Grace favourites "Plasm"

  Scenario: Each article with how many favourite it, in one command
    When I read each article's title with its favourites' count
    Then the counts are "Fable" 0 and "Plasm" 2
    And the read sent one command
    And Explain's SELECT counts in a subquery

  Scenario: An article nobody favourites counts zero
    When I read each article's title with its favourites' count
    Then "Fable" counts 0

  Scenario: Articles filtered by a count
    When I read the titles of the articles with at least 1 favourite
    Then the titles are "Plasm"

  Scenario: Articles ordered by a count
    When I read the titles of the articles, the most favourited first
    Then the titles in order are "Plasm" and "Fable"

  Scenario: A count of an ordered query is refused, as exists refuses it
    When I explain a count of the favourites ordered by person
    Then the count is refused, saying "a count query counts rows only: it cannot page, order, join or group"

# Executable acceptance specification (Reqnroll): a let! load correlated
# through a part of a key of several parts. Written before the fix (RealWorld:
# `f.Id.Article = a.Id` was accepted in exists and refused in a load).
@implemented
Feature: A load is tied to its outer record through a key's part, as exists is
  As a developer reading a join table keyed by the two ids it joins
  I want a let! load to be tied through a part of its key
  So that what exists accepts, a load accepts too

  A let! load is tied to its outer record by one equality between an inner
  and an outer column. A part of a key of several parts is such a column
  (f.Id.Article), as a field is: the load reads its records in one more
  command for every outer record at once, each matched by that part, and the
  same tie in exists reads as it did.

  # Favorite = { Id: { Article: ArticleId; Person: PersonId } }   table favorites
  Background:
    Given a configured relational database
    And the favourites' tables, with comments, made by Ddl
    And the article "Plasm"
    And the article "Fable"
    And Ada favourites "Plasm"
    And Grace favourites "Plasm"

  Scenario: An article's favourites are loaded through the key's part
    When I read the articles with their favourites, loaded through Favorite.Id.Article
    Then "Plasm" is read with the favourites of Ada and Grace, and "Fable" with none

  Scenario: The same tie in exists reads the articles someone favourites
    When I read the titles of the articles someone favourites, through Favorite.Id.Article in exists
    Then the titles are "Plasm"

# Executable acceptance specification (Reqnroll): a typed id that is a part of
# a key of several parts. Written before the implementation (ROUGH-EDGES #1 of
# the RealWorld conversion: favourites keyed by article and person had no
# foreign key, and nothing said so).
@implemented
Feature: A typed id inside a key of several parts is a reference
  As a C# developer whose join tables are keyed by the two ids they join
  I want each id in the key to refer to its record, as an id field does
  So that a row of the join table cannot outlive the rows it joins

  A part of a key record whose type is another record's typed id (ArticleId,
  PersonId) refers to that record, as a field of that type does anywhere else:
  Ddl prints a foreign key over the part's column, the schema check reports
  that foreign key missing, a row naming a record that does not exist is
  refused as the part's error, and the model lists the reference.
  [<NotReference>] on the part says it refers to nothing. A part of any other
  type refers to nothing already, and marking it is refused.

  # ArticleId = ArticleId of int64; PersonId = PersonId of int64
  # Article   = { Id: ArticleId; Title }                              table fav_articles
  # Person    = { Id: PersonId; Name }                                table fav_people
  # Favorite  = { Id: { Article: ArticleId; Person: PersonId } }      table favorites
  # Reading   = { Id: { Article: ArticleId; [<NotReference>] Person: PersonId } }  table article_readings
  Background:
    Given a configured relational database
    And the favourites' tables, made by Ddl

  Rule: Each typed id in a key refers to its record

    Scenario: Ddl prints a foreign key for each typed id in a key
      When I print the DDL of the favourites model
      Then favorites has primary key (article, person)
      And favorites has a foreign key (article) references fav_articles (id)
      And favorites has a foreign key (person) references fav_people (id)

    Scenario: The schema check finds a key part's foreign key missing
      Given the foreign key favorites_person_fkey is dropped
      When I check the favourites model against the database
      Then the check reports a missing reference for Favorite.Id.Person
      And the check reports no missing reference for Favorite.Id.Article

    Scenario: A favourite of an article that does not exist is the key part's error
      Given the person "Ada"
      When Ada favourites the article with id 999
      Then the insert fails with a reference error on Id.Article, naming favorites_article_fkey

    Scenario: The model lists the references in a key
      When I list the references the favourites model infers
      Then they include Favorite.Id.Article to Article and Favorite.Id.Person to Person
      And they include Reading.Id.Article to Article
      And they include nothing from Reading.Id.Person

  Rule: [<NotReference>] says a part refers to nothing

    Scenario: A part marked NotReference has no foreign key
      When I print the DDL of the favourites model
      Then article_readings has a foreign key (article) references fav_articles (id)
      And article_readings has no foreign key over (person)

    Scenario: A part that is not a typed id cannot be marked NotReference
      When I build a model whose key part Slot, an int, is marked NotReference
      Then the model is refused for Slotted, saying "is marked NotReference, but an int refers to nothing already"

# Executable acceptance specification (Reqnroll): a delete that rows of other
# records still refer to. Written before the implementation (RealWorld: an
# article with comments failed to delete with the database's foreign key
# failure, and the conversion deleted its comments and favourites by hand).
@implemented
Feature: A delete that other records still refer to says which, as a value
  As a C# developer deleting a record other aggregates refer to
  I want to be told which record and field still refer to it
  So that I delete those first, in the same transaction, and no row is left dangling

  A record whose key another record's field holds (a typed id, a key's part)
  cannot be deleted while such a row is there: Plasm writes no ON DELETE
  CASCADE. The delete fails as invalid changes, a field error on the record
  and field that refer to it (Comment.Article, Favorite.Id.Article, a
  linked list's Card.Labels), of the
  kind FieldErrorKind.Referenced, saying "Comment.Article still refers to
  this Article: delete them first, in the same transaction". A bulk delete
  that one of its rows is referred to fails the same way. PostgreSQL names
  the constraint, which is the reference's; SQLite names the table and
  columns where it can, and where it cannot, every reference to the record is
  named. C# is given Invalid, the problem of the kind ProblemKind.Referenced.

  # Article  = { Id: ArticleId; Title }                         table fav_articles
  # Person   = { Id: PersonId; Name }                           table fav_people
  # Favorite = { Id: { Article: ArticleId; Person: PersonId } } table favorites
  # Reading  = { Id: { Article: ArticleId; [<NotReference>] Person: PersonId } }
  # Comment  = { Id: CommentId; Article: ArticleId; Body }      table article_comments
  # Label    = { Id: LabelId; Name }                            table board_labels
  # Card     = { Id: CardId; Title; [<JoinTable "card_labels">] Labels: Label list }
  Background:
    Given a configured relational database
    And the favourites' tables, with comments, made by Ddl
    And the article "Plasm"

  Scenario: An article with a comment is not deleted, and the comment's field is named
    Given a comment on "Plasm"
    When I delete the article "Plasm"
    Then the delete is refused as still referred to by Comment.Article
    And the article "Plasm" is still there

  Scenario: An article someone favourites is not deleted, and the key's part is named
    Given Ada favourites "Plasm"
    When I delete the article "Plasm"
    Then the delete is refused as still referred to by Favorite.Id.Article
    And the article "Plasm" is still there

  Scenario: A label a card still links to is not deleted, and the card's linked list is named
    Given a card "Plan" linked to the label "urgent"
    When I delete the label "urgent"
    Then the delete is refused as still referred to by Card.Labels
    And the label "urgent" is still there

  Scenario: A bulk delete of an article with a comment is refused the same way
    Given a comment on "Plasm"
    When I delete every article in one bulk delete
    Then the delete is refused as still referred to by Comment.Article
    And the article "Plasm" is still there

  Scenario: Its comments and favourites deleted first, in the same transaction, the article goes
    Given a comment on "Plasm"
    And Ada favourites "Plasm"
    When I delete the article "Plasm" after its comments and favourites, in one transaction
    Then no article, comment or favourite is left

  @sqlite
  Scenario: On SQLite a failure that names no table names every reference to the record
    Given a trigger on the articles
    And a comment on "Plasm"
    When I delete the article "Plasm"
    Then the delete is refused as still referred to by each of Comment.Article, Favorite.Id.Article and Reading.Id.Article
    And the article "Plasm" is still there

  Scenario: C# is given Invalid, the problem of the kind Referenced
    Given a comment on "Plasm"
    When C# deletes the article "Plasm"
    Then C# is given Invalid on "comment.article", of the kind Referenced, saying "Comment.Article still refers to this Article: delete them first, in the same transaction"

# Executable acceptance specification (Reqnroll): Explain lists every command
# a read sends. Written before the fix (RealWorld: `select (a.Id, a.Tags)`
# brought the tags, but Explain showed `a.id` selected twice and no load).
@implemented
Feature: Explain lists every command a read sends
  As a developer reading a query's plan before it runs
  I want Explain to show each command the read will send
  So that a command no plan shows never surprises me

  Explain describes a read without running it: its own SELECT and each load
  of what its records own or link, one more command per batch of keys. A
  projection that selects a whole record, or a list a record owns or links on
  its own (`select (c.Id, c.Tags)`), loads that list as the record's read
  does, and Explain lists that load too; the list's key is selected once,
  shared with the column that already reads it. The specs check every read
  they make against its Explain (tests/Plasm.Specs.Steps/ExplainGuard.fs).

  Background:
    Given a configured relational database
    And tags "urgent", "docs" and "bug", and cards, linked through card_tags
    And a card linked to "urgent" and "docs"

  Scenario: A projection of a linked list on its own: Explain lists its load, and selects the key once
    When I explain the cards' ids with their tags
    Then Explain lists the load "Tags" of Tag
    And Explain's own SELECT reads the card's id once
    When I read the cards' ids with their tags
    Then the read sent Explain's commands, its own SELECT and the load, once each
    And the card's tags are "docs" and "urgent"

  Scenario: A projection of a whole record: Explain lists what the record links
    When I explain the cards, whole, with their titles
    Then Explain lists the load "Tags" of Tag
    When I read the cards, whole, with their titles
    Then the read sent Explain's commands, its own SELECT and the load, once each

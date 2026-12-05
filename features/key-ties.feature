# Executable acceptance specification (Reqnroll): a key of several parts
# compared whole with another row's, in a condition, a join and a load.
# Written before the implementation (composite keys, slices 1 and 2).
@implemented
Feature: A key of several parts ties rows as a key of one does
  As a developer whose records are keyed by several parts
  I want to compare a whole key with the key another row holds
  So that I write s.Id.Release = r.Id, not each part by hand

  A key of several parts compared with = against another row's key of the
  same type (a key, a reference to one, a key's part that refers to one) is
  each part compared with its own, all of them together. An optional one
  compared with Some of a key is the same, with no part absent. A value of
  several columns that is not a key (Release.Window) is not compared with
  another row's: that is refused, naming it.

  # ProjectId  = ProjectId of Guid                (no record keyed by it: no reference)
  # ReleaseKey = { Project: ProjectId; Number: int }
  # Span       = { Opens: int; Closes: int }
  # Release    = { Id: ReleaseKey; Name; Window: Span; Follows: ReleaseKey option }  table kt_releases
  # StepKey    = { Release: ReleaseKey; Position: int }
  # Step       = { Id: StepKey; Title }                                               table kt_steps
  Background:
    Given a configured relational database
    And the releases' tables, made by Ddl
    And the releases core#1 "1.0", core#2 "2.0" following core#1, and web#1 "w1"
    And the steps core#1 1 "build", core#1 2 "ship", core#2 1 "build" and web#1 1 "ship"

  Rule: In a condition and a join

    Scenario: The releases with a step titled "ship", through Step.Id.Release in exists
      When I read the names of the releases with a step titled "ship", through Step.Id.Release in exists
      Then the release names are "1.0" and "w1"

    Scenario: Steps joined to their releases on the whole key
      When I join the steps to the releases on Step.Id.Release = Release.Id
      Then the pairs are "1.0 build", "1.0 ship", "2.0 build" and "w1 ship"

    Scenario: The releases following "1.0", through Follows = Some of a key in exists
      When I read the names of the releases following "1.0", through Release.Follows = Some Release.Id in exists
      Then the release names are "2.0"

    Scenario: A value of several columns compared with another row's is refused, naming it
      When I read the releases with the window of another release
      Then the comparison is refused, saying "Release.Window is a Span stored in several columns (window_opens, window_closes), which is compared with another row's only as a key: compare its fields one by one"

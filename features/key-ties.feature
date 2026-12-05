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

  A whole key of several parts is selected as a value of its type, read from
  its parts' columns, and grouped by as every part; a value of several
  columns that is not a key is selected only through its fields.

  A let! load is tied to its outer record by one or more equalities of an
  inner column with an outer one, read by the resolver a condition reads by; a
  whole key of several parts counts as its parts, paired in order. It reads
  its records in one more command for every outer record at once, matching
  the inner rows' columns against the outer values sent as one list a column,
  whatever their number. An outer record with any part absent finds nothing.
  A value of several columns that is not a key ties no load: that is refused,
  naming it.

  # ProjectId  = ProjectId of Guid                (no record keyed by it: no reference)
  # ReleaseKey = { Project: ProjectId; Number: int }
  # Span       = { Opens: int; Closes: int }
  # Release    = { Id: ReleaseKey; Name; Window: Span; Follows: ReleaseKey option }  table kt_releases
  # StepKey    = { Release: ReleaseKey; Position: int }
  # Step       = { Id: StepKey; Title }                                               table kt_steps
  # Account    = { Id: { Tenant: int; Code: string }; Name }                           table kt_accounts
  # Invoice    = { Id: { Tenant: int; Serial: int }; AccountCode: string; Amount }     table kt_invoices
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

  Rule: A load's tie

    Scenario: Each release with its steps, loaded through Step.Id.Release in one more command
      When I read the releases with their steps, loaded through Step.Id.Release
      Then the releases' steps are "1.0: build, ship", "2.0: build" and "w1: ship"
      And the steps were read in one command, sending one list for each part of the release's key

    Scenario: Each release with its last step, by a load that takes one
      When I read the releases with their last step, loaded through Step.Id.Release
      Then the releases' steps are "1.0: ship", "2.0: build" and "w1: ship"

    Scenario: Each release with the titles of its steps, by a load that selects
      When I read the releases with the titles of their steps, selected through Step.Id.Release
      Then the releases' steps are "1.0: build, ship", "2.0: build" and "w1: ship"

    Scenario: Each release with the releases following it, through an optional key
      When I read the releases with the releases following them, loaded through Release.Follows = Some Release.Id
      Then the releases' followers are "1.0: 2.0", "2.0: none" and "w1: none"

    Scenario: Each release with the release it follows, by referredBy over an optional key
      When I read the releases with the release each follows, by referredBy
      Then the releases followed are "1.0: none", "2.0: 1.0" and "w1: none"

    Scenario: Each step with its release, by referredBy through a part of the step's key
      When I read the steps with their release, by referredBy
      Then the steps' releases are "build: 1.0", "ship: 1.0", "build: 2.0" and "ship: w1"

    Scenario: Each account with its invoices, tied by two equalities, a part of each key
      Given the accounts 1 "acme", 2 "acme" and 1 "zeta"
      And the invoices 1/1 of "acme", 1/2 of "zeta", 2/1 of "acme" and 2/2 of "acme"
      When I read the accounts with their invoices, tied by Invoice.Id.Tenant = Account.Id.Tenant and Invoice.AccountCode = Account.Id.Code
      Then the accounts' invoices are "1 acme: 1", "1 zeta: 2" and "2 acme: 1, 2"

    Scenario: Explain shows the load's command, matching both columns of the release against one list a part
      When I explain the releases with their steps, loaded through Step.Id.Release
      Then the load reads kt_steps where its project and number are among the rows of two lists

    Scenario: A load tied by a value of several columns that is not a key is refused, naming it
      When I explain the releases with the releases of the same window, loaded through Release.Window
      Then the comparison is refused, saying "Release.Window is a value stored in several columns (window_opens, window_closes), which a load is not tied by: tie it by one of its fields"

  Rule: A whole key selected and grouped by

    Scenario: The keys of the releases named "1.0" and "w1", selected whole
      When I select the keys of the releases named "1.0" and "w1"
      Then the keys selected are core#1 and web#1

    Scenario: Each release's key with its number of steps, grouped by Step.Id.Release
      When I count the steps grouped by Step.Id.Release
      Then the releases' step counts are "core#1: 2", "core#2: 1" and "web#1: 1"

    Scenario: A value of several columns that is not a key, selected, is refused, naming it
      When I explain the windows of the releases, selected
      Then the comparison is refused, saying "Release.Window is a Span stored in several columns; select its fields, or the whole Release"

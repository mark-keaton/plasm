# Executable acceptance specification (Reqnroll): a let! load tied through a
# field of a value stored in the row. Written before the change (a load took a
# field or a key's part; exists took any column).
@implemented
Feature: A load is tied through what exists reads, a value's field among them
  As a developer loading the records that refer to a value's field
  I want a let! load to be tied by the same columns exists reads
  So that what exists accepts, a load accepts too

  A load's tie and a query's conditions read a column by one resolver: a
  field, a part of the record's key, or a field of a value the row stores
  (p.Home.City). A load is tied by equalities of two such columns, and
  reads its records in one more command for every outer record at once. A
  key of several columns (s.Id.Release) ties as its parts do
  (key-ties.feature); a value of several columns that is not a key ties
  nothing: it is refused, naming it, and saying to tie by one of its fields.

  # City   = { Id: CityId; Name }                                   table cities
  # Person = { Id: PersonId; Home: { Street; City: CityId; Near }; Work: Address option }  table people
  Background:
    Given a configured relational database
    And the cities "Leeds", "York" and "Hull", and people at home in them, made by Ddl
    And Ada and Grace live in "Leeds", and Alan in "York"

  Scenario: Each city with the people whose home is in it, loaded through Person.Home.City
    When I read the cities with their people, loaded through Person.Home.City
    Then "Leeds" has 2 people, "York" 1 and "Hull" none

  Scenario: The same tie in exists reads the cities someone lives in
    When I read the names of the cities someone lives in, through Person.Home.City in exists
    Then the city names are "Leeds" and "York"

  Scenario: A load tied by a whole value of several columns is refused, naming it
    When I explain the people with their neighbours, loaded through Person.Home
    Then the load is refused, saying "Person.Home is a value stored in several columns (home_street, home_city, home_near), which a load is not tied by: tie it by one of its fields"

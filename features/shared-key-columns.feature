# Executable acceptance specification (Reqnroll): a reference over several
# columns that shares its tenant column with the record's key. Written before
# the implementation (composite keys, slice 6).
@implemented
Feature: A reference may share its tenant column with the key
  As a developer whose tables are keyed by tenant
  I want an order's customer, in the same tenant, stored in the order's own tenant column
  So that the database holds one tenant per row and a foreign key over it

  A reference to a key of several parts may name, with [<Column>], a column of
  the record's own key for one of its parts: Order.Customer over (tenant,
  customer_number) shares tenant with Order.Id. The column is written once,
  from the key; the reference's part is read from it as the key's is. A
  reference whose shared part differs from the key's is refused before
  anything is sent, naming both fields. Ddl declares the column once and the
  foreign key over every column of the reference, the schema check compares
  it, and a violation of that foreign key, or of a uniqueness over the shared
  column, is the error of the field it belongs to. Any other sharing (two
  fields that are not a key and a reference to a key, an optional reference,
  parts of different types) is refused as before: "both map to the column".

  # CustomerKey = { Tenant: string; Number: int }
  # Customer    = { Id: CustomerKey; Name }                                      table sk_customers
  # OrderKey    = { Tenant: string; Number: int }
  # Order       = { Id: OrderKey; [<Column("tenant", "customer_number")>] Customer: CustomerKey;
  #                 [<Unique(Within = [| "Tenant" |])>] Reference: string }      table sk_orders
  Background:
    Given a configured relational database
    And the customers' and orders' tables, the orders' tenant shared with their customer
    And the customers acme#7 "Ada", acme#8 "Bob" and globex#7 "Cy"

  Rule: The shared column is written once, from the key, and read for both

    Scenario: An order is written with its customer, the tenant once
      When I insert the order acme#1 "R-1" for the customer acme#7
      Then the order row acme#1 holds tenant acme and customer_number 7
      And the insert named the column tenant once

    Scenario: An order is read with its customer's key
      Given the order acme#1 "R-1" for the customer acme#7
      Then the orders of acme read are acme#1 "R-1" for acme#7

    Scenario: An order's customer changes within its tenant
      Given the order acme#1 "R-1" for the customer acme#7
      When I change the customer of the order acme#1 to acme#8
      Then the orders of acme read are acme#1 "R-1" for acme#8

    Scenario: Orders joined to their customers on the whole reference
      Given the order acme#1 "R-1" for the customer acme#7
      And the order acme#2 "R-2" for the customer acme#8
      When I join the orders to their customers on Order.Customer = Customer.Id
      Then the pairs are "R-1 Ada" and "R-2 Bob"

    Scenario: Each customer with its latest order, by a load that takes one
      Given the order acme#1 "R-1" for the customer acme#7
      And the order acme#2 "R-2" for the customer acme#7
      And the order acme#3 "R-3" for the customer acme#8
      When I read the customers of acme with their latest order, loaded through Order.Customer
      Then the customers' latest orders are "Ada: R-2" and "Bob: R-3"

    Scenario: Orders are paged per customer with pageEach, each column listed once
      Given the order acme#1 "R-1" for the customer acme#7
      And the order acme#2 "R-2" for the customer acme#7
      And the order acme#3 "R-3" for the customer acme#8
      When I read the orders of acme, newest first, one of each value of Order.Customer
      Then the orders read per customer are "acme#7: R-2" and "acme#8: R-3", in one command

  Rule: What the shared column cannot hold is refused, on the field it belongs to

    Scenario: A customer of another tenant is refused before anything is sent, naming both fields
      When I insert the order acme#2 "R-2" for the customer globex#7
      Then the order is refused on Customer, saying "Order.Customer.Tenant is globex and Order.Id.Tenant is acme: they share the column tenant"
      And nothing was sent for the order

    Scenario: A customer that does not exist is the Customer field's error
      When I insert the order acme#3 "R-3" for the customer acme#9
      Then the order is refused on Customer, as a foreign key error naming sk_orders_tenant_customer_number_fkey

    Scenario: A reference used twice within a tenant is the Reference field's error
      Given the order acme#1 "R-1" for the customer acme#7
      When I insert the order acme#4 "R-1" for the customer acme#8
      Then the order is refused on Reference, as a uniqueness error naming sk_orders_tenant_reference_key

  Rule: The tables state and check the shared column

    Scenario: Ddl declares the column once and the foreign key over the reference's columns
      When I print the DDL of the orders
      Then sk_orders declares the column tenant once
      And sk_orders declares "foreign key (tenant, customer_number) references sk_customers (tenant, number)"

    Scenario: The schema check finds nothing to refuse
      When I check the orders' model against the database
      Then no issue is reported for the orders

    Scenario: The schema check finds the foreign key over the shared column missing
      Given the orders lose their foreign key sk_orders_tenant_customer_number_fkey
      When I check the orders' model against the database
      Then a missing reference is reported for Order.Customer

  Rule: Any other sharing is refused as before

    Scenario Outline: <records> is refused
      When I build a model of orders where <records>
      Then the model is refused, saying "<message>"

      Examples:
        | records                                       | message                                                                       |
        | an optional customer shares the tenant        | Id and Customer both map to the column tenant; give each field its own column |
        | a plain field shares the tenant               | Id and Region both map to the column tenant; give each field its own column   |
        | the customer's part of another type shares it | Id and Customer both map to the column tenant; give each field its own column |

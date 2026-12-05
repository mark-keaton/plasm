namespace Plasm.Specs.SharedKeyColumns

open Plasm

/// shared-key-columns.feature: orders keyed by tenant and number, whose
/// customer, in the same tenant, is stored over the order's tenant column.
type CustomerKey = { Tenant: string; Number: int }

[<Table "sk_customers">]
type Customer = { Id: CustomerKey; Name: string }

type OrderKey = { Tenant: string; Number: int }

[<Table "sk_orders">]
type Order =
    { Id: OrderKey
      [<Column("tenant", "customer_number")>]
      Customer: CustomerKey
      [<Unique(Within = [| "Tenant" |])>]
      Reference: string }

module Schemas =
    /// Built when a scenario asks, so that a refusal fails that scenario only.
    let model () = Model.build [] [ typeof<Customer>; typeof<Order> ]

    let tables =
        "drop table if exists sk_orders, sk_customers;
         create table sk_customers (
           tenant text not null,
           number integer not null,
           name text not null,
           primary key (tenant, number));
         create table sk_orders (
           tenant text not null,
           number integer not null,
           customer_number integer not null,
           reference text not null,
           primary key (tenant, number),
           constraint sk_orders_tenant_reference_key unique (tenant, reference),
           constraint sk_orders_tenant_customer_number_fkey foreign key (tenant, customer_number) references sk_customers (tenant, number));"

/// Each other sharing, refused as before.
module Refused =
    [<Table "sk_orders">]
    type OptionalCustomer =
        { Id: OrderKey
          [<Column("tenant", "customer_number")>]
          Customer: CustomerKey option }

    [<Table "sk_orders">]
    type PlainField =
        { Id: OrderKey
          [<Column "tenant">]
          Region: string }

    type NumberedCustomerKey = { Tenant: int; Number: int }

    [<Table "sk_numbered_customers">]
    type NumberedCustomer = { Id: NumberedCustomerKey; Name: string }

    [<Table "sk_orders">]
    type OtherType =
        { Id: OrderKey
          [<Column("tenant", "customer_number")>]
          Customer: NumberedCustomerKey }

    let models =
        Map
            [ "an optional customer shares the tenant", [ typeof<Customer>; typeof<OptionalCustomer> ]
              "a plain field shares the tenant", [ typeof<PlainField> ]
              "the customer's part of another type shares it", [ typeof<NumberedCustomer>; typeof<OtherType> ] ]

namespace Plasm.Specs

open System
open System.Text.RegularExpressions
open System.Threading.Tasks
open Reqnroll
open Plasm
open Plasm.Specs.SharedKeyColumns

[<Binding>]
type SharedKeyColumnSteps(w: World) =

    let repo () = w.Get<Repo> "skRepo"
    let quoted (text: string) = [ for m in Regex.Matches(text, "\"([^\"]+)\"") -> m.Groups.[1].Value ]

    let key (k: string) =
        let parts = k.Split '#'
        parts.[0], int parts.[1]

    let order (k: string) (reference: string) (customer: string) =
        let t, n = key k
        let ct, cn = key customer
        { Id = { Tenant = t; Number = n }; Customer = { Tenant = ct; Number = cn }; Reference = reference }

    let insertOrder (k: string) (reference: string) (customer: string) =
        task {
            w.MarkCommands()
            let! r = repo().Transact(Tx.insert (order k reference customer): Tx<Order, unit>)
            w.Set("skWrite", r)
            return r
        }

    let errors () =
        match w.Get<Result<Order, TransactionError<unit>>> "skWrite" with
        | Error { Failure = TxFailure.InvalidChanges(_, errors) } -> errors
        | other -> failwithf "expected the order to be refused, got %A" other

    [<StepDefinition("the customers' and orders' tables, the orders' tenant shared with their customer")>]
    member _.Tables() =
        task {
            let model = ok (Schemas.model ())
            do! w.Db.MakeTables(Schemas.tables, model)
            w.Set("skModel", model)
            w.Set("skRepo", w.Db.RepoWith(model = model))
        }
        :> Task

    [<StepDefinition("^the customers ((?:\\w+#\\d+ \"[^\"]+\"(?:, | and )?)+)$")>]
    member _.Customers(text: string) =
        task {
            for m in Regex.Matches(text, "(\\w+#\\d+) \"([^\"]+)\"") do
                let t, n = key m.Groups.[1].Value
                let! r = repo().Transact(Tx.insert { Id = { Tenant = t; Number = n }; Name = m.Groups.[2].Value }: Tx<Customer, unit>)
                ok r |> ignore
        }
        :> Task

    [<StepDefinition("^the order (\\w+#\\d+) \"(.*)\" for the customer (\\w+#\\d+)$")>]
    member _.GivenOrder(k: string, reference: string, customer: string) =
        task {
            let! r = insertOrder k reference customer
            ok r |> ignore
        }
        :> Task

    [<StepDefinition("^I insert the order (\\w+#\\d+) \"(.*)\" for the customer (\\w+#\\d+)$")>]
    member _.InsertOrder(k: string, reference: string, customer: string) = insertOrder k reference customer :> Task

    [<StepDefinition("^the order row (\\w+)#(\\d+) holds tenant (\\w+) and customer_number (\\d+)$")>]
    member _.Row(t: string, n: int, tenant: string, customer: int) =
        task {
            ok (w.Get<Result<Order, TransactionError<unit>>> "skWrite") |> ignore
            let! stored =
                w.Db.Scalar<obj>("select tenant || '/' || customer_number from sk_orders where tenant = @t and number = @n", [ "t", box t; "n", box n ])
            equal $"{tenant}/{customer}" (string stored) "the order's columns"
        }
        :> Task

    [<StepDefinition("the insert named the column tenant once")>]
    member _.TenantOnce() =
        let sql = w.CommandsSinceMark |> List.map (fun e -> e.Sql) |> List.filter (fun s -> s.Contains "INSERT INTO \"sk_orders\"")
        equal 1 sql.Length $"inserts: %A{sql}"
        let columns = sql.[0].Substring(0, sql.[0].IndexOf ")")
        equal 1 (Regex.Matches(columns, "\"tenant\"").Count) sql.[0]

    [<StepDefinition("^the orders of (\\w+) read are (.*)$")>]
    member _.Read(tenant: string, expected: string) =
        task {
            let! r = repo().All(plasm { for o in tableOf<Order> do where (o.Id.Tenant = tenant); orderBy o.Id.Number })

            let shown =
                ok r
                |> List.map (fun o -> $"{o.Id.Tenant}#{o.Id.Number} \"{o.Reference}\" for {o.Customer.Tenant}#{o.Customer.Number}")
                |> String.concat ", "

            equal expected shown "the orders"
        }
        :> Task

    [<StepDefinition("^I change the customer of the order (\\w+)#(\\d+) to (\\w+#\\d+)$")>]
    member _.Change(t: string, n: int, customer: string) =
        task {
            let! before = repo().One(plasm { for o in tableOf<Order> do where (o.Id.Tenant = t && o.Id.Number = n) })
            let before = (ok before).Value
            let ct, cn = key customer
            let! r = repo().Transact(Tx.update (before, { before with Customer = { Tenant = ct; Number = cn } }): Tx<Order, unit>)
            ok r |> ignore
        }
        :> Task

    [<StepDefinition("^I join the orders to their customers on Order\\.Customer = Customer\\.Id$")>]
    member _.Join() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for o in tableOf<Order> do
                        join c in tableOf<Customer> on (o.Customer = c.Id)
                        select (o.Reference, c.Name)
                    }
                )

            w.Set("tiePairs", ok r |> List.map (fun (o, c) -> $"{o} {c}") |> List.sort)
        }
        :> Task

    [<StepDefinition("^I read the customers of (\\w+) with their latest order, loaded through Order\\.Customer$")>]
    member _.Latest(tenant: string) =
        task {
            let! r =
                repo().All(
                    plasm {
                        for c in tableOf<Customer> do
                        where (c.Id.Tenant = tenant)
                        orderBy c.Name
                        let! latest = plasm { for o in tableOf<Order> do where (o.Customer = c.Id); orderByDescending o.Id.Number; take 1 }
                        return {| Customer = c; Latest = latest |}
                    }
                )

            w.Set("skLatest", ok r |> List.map (fun x -> $"""{x.Customer.Name}: {x.Latest |> List.map (fun o -> o.Reference) |> String.concat ", "}"""))
        }
        :> Task

    [<StepDefinition("^the customers' latest orders are (.*)$")>]
    member _.LatestAre(expected: string) = equal (quoted expected) (w.Get<string list> "skLatest") "the latest orders"

    [<StepDefinition("^I read the orders of (\\w+), newest first, one of each value of Order\\.Customer$")>]
    member _.PagedPerCustomer(tenant: string) =
        task {
            let orders =
                plasm { for o in tableOf<Order> do where (o.Id.Tenant = tenant); orderByDescending o.Id.Number }
                |> BuildQuery.pageEach <@ fun o -> o.Customer @> 0 1

            w.MarkCommands()
            let! r = repo().All orders
            w.Set("skPaged", ok r |> List.map (fun o -> $"{o.Customer.Tenant}#{o.Customer.Number}: {o.Reference}") |> List.sort)
        }
        :> Task

    [<StepDefinition("^the orders read per customer are (.*), in one command$")>]
    member _.PagedAre(expected: string) =
        equal (quoted expected) (w.Get<string list> "skPaged") "the orders read"
        equal 1 w.CommandsSinceMark.Length $"commands: %A{w.CommandsSinceMark |> List.map (fun e -> e.Sql)}"

    [<StepDefinition("^the order is refused on (\\w+), saying \"(.*)\"$")>]
    member _.RefusedSaying(field: string, text: string) =
        let errors = errors ()
        check (errors |> List.exists (fun e -> e.Field = field && e.Message.Contains text)) $"the errors are %A{errors}"

    [<StepDefinition("nothing was sent for the order")>]
    member _.NothingSent() =
        let sql = w.CommandsSinceMark |> List.map (fun e -> e.Sql)
        equal 0 sql.Length $"commands: %A{sql}"

    [<StepDefinition("^the order is refused on (\\w+), as a foreign key error naming (\\w+)$")>]
    member _.ForeignKey(field: string, name: string) =
        let errors = errors ()
        check (errors |> List.exists (fun e -> e.Field = field && e.Kind = FieldErrorKind.ForeignKeyConstraint name)) $"the errors are %A{errors}"

    [<StepDefinition("^the order is refused on (\\w+), as a uniqueness error naming (\\w+)$")>]
    member _.Unique(field: string, name: string) =
        let errors = errors ()
        check (errors |> List.exists (fun e -> e.Field = field && e.Kind = FieldErrorKind.UniqueConstraint name)) $"the errors are %A{errors}"

    [<StepDefinition("I print the DDL of the orders")>]
    member _.Ddl() =
        w.Set("skDdl", Repo(w.Get<Model> "skModel", w.Db.Provider).Ddl())

    [<StepDefinition("sk_orders declares the column tenant once")>]
    member _.DdlTenantOnce() =
        let ddl = w.Get<string> "skDdl"
        let start = ddl.IndexOf "create table \"sk_orders\""
        let start = if start >= 0 then start else ddl.IndexOf "create table sk_orders"
        check (start >= 0) ddl
        let table = ddl.Substring(start, ddl.IndexOf(");", start) - start)
        equal 1 (Regex.Matches(table, "(?m)^\\s*\"?tenant\"? ").Count) table

    [<StepDefinition("^sk_orders declares \"(.*)\"$")>]
    member _.Declares(text: string) =
        let ddl = (w.Get<string> "skDdl").Replace("\"", "")
        check (ddl.Contains text) ddl

    [<StepDefinition("I check the orders' model against the database")>]
    member _.Check() =
        task {
            let! r = repo().CheckSchema()
            w.Set("skIssues", ok r)
        }
        :> Task

    [<StepDefinition("no issue is reported for the orders")>]
    member _.NoIssue() =
        let issues = w.Get<SchemaIssue list> "skIssues"
        equal [] issues "the issues"

    [<StepDefinition("^the orders lose their foreign key (\\w+)$")>]
    member _.Drop(name: string) = w.Db.DropConstraint("sk_orders", name)

    [<StepDefinition("^a missing reference is reported for Order\\.Customer$")>]
    member _.MissingReference() =
        let issues = w.Get<SchemaIssue list> "skIssues"
        check (issues |> List.exists (fun i -> i.Kind = SchemaIssueKind.MissingReference && i.Record = "Order" && i.Field = Some "Customer")) $"the issues are %A{issues}"

    [<StepDefinition("^I build a model of orders where (.*)$")>]
    member _.Build(records: string) = w.Set("skBuild", Model.build [] Refused.models.[records])

    [<StepDefinition("^the model is refused, saying \"(.*)\"$")>]
    member _.Refused(text: string) =
        match w.Get<Result<Model, ConfigError list>> "skBuild" with
        | Ok _ -> failwith "the model was built"
        | Error errors -> check (errors |> List.exists (fun e -> e.Message.Contains text)) $"the errors are %A{errors}"

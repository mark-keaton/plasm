# Types and records

Plasm stores the domain's own types. Most of how a value is stored follows
from its type, so there is no mapping to write. The examples are the shop of
[`examples/Plasm.Examples/Model.fs`](../../examples/Plasm.Examples/Model.fs).

## Ids

A single-case wrapper is stored as its value. Each record gets its own id
type, so mixing a `CustomerId` with an `OrderId` does not compile.

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
type CustomerId = CustomerId of int64
type OrderId = OrderId of int64
type ProductId = ProductId of int64
```

A field of another record's id type is a reference to that record:
`OrderLine.ProductId` references `products`. So is an id among a union case's
fields or a value's fields, named by its path (`Status.borrower`,
`Home.City`), in a column that is NULL when that case is not the one stored,
or the value or the field is absent. `[<NotReference>]` says a field is only
a value.

A key of several fields is a record of them as the Id. The key's parts are
the table's own columns, by their own names, so the `Id` below is stored as
`repo` and `number`, under `primary key (repo, number)`:

<!-- from: tests/Plasm.Specs.Steps/CompositeKeySteps.fs -->
```fsharp
type IssueKey = { Repo: string; Number: int }

[<Table "keyed_issues">]
type Issue =
    { Id: IssueKey
      Title: string
      [<Version>]
      Version: int }
```

Its parts are scalars, none of them optional, and there are at least two,
since a key of one part is a single-case wrapper. The insert gives every part,
because nothing is generated. A query reads a part as a column (`i.Id.Number`)
and compares a whole key with `=`. A key has no order of its own, so a query
orders by its parts. A change finds the row by every part and its version, and
a part cannot be changed.

A field of another record's key record refers to that record over every part.
Its columns are the field's column followed by the key's parts, so
`Blocker: TicketKey` is `blocker_project` and `blocker_number`, unless
`[<Column("project", "ticket_number")>]` names them, one name per part in the
key record's order. An optional one stores every part, or none. A key record
inside an Id is part of this record's key and a reference too, with the
table's own columns for its parts, as every part of an Id has. So is a typed
id inside an Id: a join table keyed by the two ids it joins,
`{ Id: { Article: ArticleId; Person: PersonId } }`, has
`primary key (article, person)` and a foreign key from each column to its
record's table. `[<NotReference>]` says a field or a part of a key type refers
to no row. A list of records holding the owner's key is owned, as for a key of one
part; each level is loaded in one command, with the owners' keys sent as an
array per part. An upsert, or an insert of the missing records, takes the
whole key as its conflict target, every part. A linked list joins such
records on either side: the join table has a column per part of each side's
key, `<record>_<part>`. A whole key compared with `=` against another row's
key of the same type, in a condition (`s.Id.Release = r.Id` in `exists`), a
join's `on`, or through an optional one (`r.Follows = Some p.Id`), is each part
compared with its own; `List.exists` and `List.forall` over an owned list tie
its rows to the owner by every part. `List.contains i.Id keys` finds the
records of a list of keys, sent as one list a part, so a prepared query's
list is the same command whatever its length; `BuildQuery.pageEach` over a
key of several parts pages each value of all its parts. A whole key, or a
reference to one, is selected as a value of its type (`select r.Id`), read
from its parts' columns, and grouped by as every part
(`groupBy s.Id.Release; select (s.Id.Release, Agg.count ())`). A value of several
columns that is not a key is not compared with another row's: that is
refused, naming it.

A reference to a key of several parts may share a column with its record's
own key, where `[<Column>]` names it: an order keyed by
`{ Tenant: string; Number: int }` refers to its customer, in the same tenant,
with `[<Column("tenant", "customer_number")>] Customer: CustomerKey`. The
column is declared and written once, from the key, and read for both; a
customer of another tenant is refused before anything is sent, "Order.Customer.Tenant
is globex and Order.Id.Tenant is acme: they share the column tenant". The
foreign key is over (tenant, customer_number), and its violation is the
Customer field's error. An optional reference, a field that is not a
reference, or parts of different types sharing a column are refused, "Id and
Customer both map to the column tenant".

A record keyed by several parts can be owned: its key holds its owner's,
`{ Id: { Ticket: TicketKey; Position: int }; Text: string }` in `Ticket.Tasks`,
and that part is the reference to the owner. It is read with the owner in one
command a level, in the order of every column of its key; one added is
written with the key it has, one removed is deleted by every part of its key,
and one whose key names another owner is refused on its Id, "Task core/2/5
does not belong to this Ticket", never moved.

## Validated values

A type with a `create` function is read back through it. Plasm looks for one
function: public, static, named `create`, on the type or in its same-named
module, of exactly `'P -> Result<'T, string>`, where `'P` is the type it wraps
(`int` here; `string | null` for text under nullable checking). One of
another shape is refused when the model is built, saying why; a function by
any other name, such as `tryCreate`, is not looked for. A stored value the
domain refuses is an error when it is read, never a value in your program.

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
type Quantity =
    private
    | Quantity of int

    member q.Value =
        let (Quantity v) = q
        v

    static member create(v: int) : Result<Quantity, string> =
        if v > 0 then Ok(Quantity v) else Error $"quantity must be positive, got {v}"
```

## Unions

A fieldless union is stored as its case name:

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
type PaymentStatus =
    | Pending
    | Succeeded
    | Failed
```

A union with fields is spread over columns. `OrderStatus` is stored in
`status` and `status_reason`, so an order cannot be cancelled without a
reason, in F# or in the database:

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
type OrderStatus =
    | Draft
    | Published
    | Cancelled of reason: string
```

Two cases may have a field of the same name: they share its column, so the
types must agree. If they differ, the model is refused, with a message
saying to rename one.

A case's field may be an option (`Claimed of by: Person option`): its column
holds NULL when the value is `None`, as it does for every row of another
case, and the row reads back as the case it was written as.

## Stored records

A record names its table. Its key is its field named `Id`, generated by the
database when it is an integer. A column is named after its field, in
snake_case. What the types cannot say is an attribute on the field.

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
[<Table "customers">]
type Customer =
    { Id: CustomerId
      Name: string
      [<Unique>]
      Email: string }
```

| Attribute | What it says |
|---|---|
| `[<Table "name">]` | the record's table |
| `[<Unique>]` | the field is unique; a violation is that field's error |
| `[<Version>]` | the field counts the record's writes, for optimistic concurrency |
| `[<OrderedBy>]` | the order an owned or linked list is read in |
| `[<JoinTable "name">]` | the join table a linked list goes through |
| `[<Generated>]`, `[<Assigned>]` | whether the database or the application gives the value |
| `[<NotReference>]` | an id-typed field that refers to nothing |

The attributes live in `Plasm.Annotations`, which has no dependencies.

## What a record owns

A list, record or option of a stored record that holds the owner's key is
owned. An order owns its lines: they are read with it, in the order of their
key, and written with it by difference.

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
[<Table "orders">]
type Order =
    { Id: OrderId
      CustomerId: CustomerId option
      Status: OrderStatus
      Total: decimal
      PlacedAt: DateTime
      [<Version>]
      Version: int
      Lines: OrderLine list }
```

A time is stored as an instant in UTC. A `DateTime` field holds a value of
Kind Utc and a `DateTimeOffset` one at the offset zero; any other is refused
before anything is sent, a write as an invalid change of that field and a
query as a failure naming the value. Give a time Kind Utc with
`DateTime.SpecifyKind`, or convert a local one with `ToUniversalTime()`.

A field can be unique within others, as a name within its tenant:
`[<Unique(Within = [| nameof the<Tag>.Tenant |])>]` on `Name` is one
constraint over (tenant, name), and a duplicate within a tenant is the Name
field's error. Within may name a part of the record's key of several parts:
on `{ Id: { Tenant: string; Number: int }; Email: string }`, `Email` unique
within `Tenant` is unique (tenant, email), and `Bulk.upsert` can take
`fun m -> (m.Id.Tenant, m.Email)` as its conflict target.

Nothing is loaded lazily and nothing is left unloaded: an empty list always
means the order has no lines.

A record a list owns has a table of its own, and a query can read it like any
other: alone, joined, or projected; what it reads are rows of that table,
without their owner. [Joins](queries.md#joins) reads order lines so.

An owned record refers to another aggregate as any record does, by its id:
the line's ProductId is a column with a foreign key, and reading an order
never reads the product.

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
and [<Table "order_lines">] OrderLine =
    { Id: OrderLineId
      OrderId: OrderId
      ProductId: ProductId
      Quantity: Quantity
      UnitPrice: decimal }
```

A record can hold several lists: each owned or linked list is loaded by a
command of its own when the record is read, and written as the difference
when it is changed; a `[<Json>]` list is a value in the record's own row.
Kanban's card owns its comments, links its labels and keeps its checklist in
its row.

<!-- from: examples/Kanban/src/Shared/Domain.fs -->
```fsharp
[<Table "cards">]
type Card =
    { Id: CardId
      Board: BoardId
      Title: Title
      Stage: Stage
      // ...
      [<Json>]
      Checklist: ChecklistItem list
      [<OrderedBy(nameof the<Comment>.At)>]
      Comments: Comment list
      [<JoinTable("card_labels", "card_id", "label_id"); OrderedBy(nameof the<Tag>.Name)>]
      Labels: Tag list
      // ...
```

## What a record links to

A list of stored records that do not hold the owner's key is linked through a
join table. Writing the article writes only the links; a tag is a shared row.

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
[<Table "articles">]
type Article =
    { Id: ArticleId
      Title: string
      [<JoinTable "article_tags"; OrderedBy(nameof the<Tag>.Name)>]
      Tags: Tag list }
```

## A list of plain values

A list of scalars is one array column in its owner's row, from the type alone.
A scalar here is a built-in type, a single-case wrapper, a type read through
its `create`, or a fieldless union, so `string list` is `text[]` and a
`CustomerId list` over `int64` is `bigint[]`. What the list holds decides: a
list of stored records is owned or linked; a list of scalars is an array; a
list of anything else is refused, and `[<Json>]` stores it as one document
instead. The array is read and written whole and is never NULL, since an empty
list is an empty array. Each element is read as its own column would be. A
query tests an array with `List.contains` (`= ANY`) and `List.isEmpty`
(`cardinality`), and refuses anything else over it by name.

## The model

The model is built from the records that are not owned. Anything the types
leave ambiguous is an error here, reported with the record and the field.

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
    let all = [ typeof<Customer>; typeof<Product>; typeof<Order>; typeof<Payment>; typeof<Article>; typeof<Tag> ]

    /// Checked once at start-up; every problem is reported with model and field.
    let model = Model.buildOrFail [] all
```

## The rules stay in the domain

The rules are plain functions over the records, with no persistence in them.
Plasm stores the record they return and validates nothing itself.

<!-- from: examples/Plasm.Examples/Model.fs -->
```fsharp
    let cancel (reason: string) (order: Order) : Result<Order, OrderError> =
        match order.Status with
        | Cancelled _ -> Error AlreadyCancelled
        | _ when String.IsNullOrWhiteSpace reason -> Error ReasonRequired
        | Draft
        | Published -> Ok { order with Status = Cancelled(reason.Trim()) }
```

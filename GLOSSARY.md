# Knjigoteka

A chain of branches that both sells books and lends them. Customers use a mobile app; staff use a Windows app.

## Language

### Places

**Branch**:
A physical location where books are sold and lent.
_Avoid_: Store, shop, radnja, filijala, poslovnica

**Closing notice**:
The admin's announcement that a branch will close, given at least a week before the branch is removed.
_Avoid_: Shutdown, deactivation

**Central warehouse**:
The stock that orders are delivered from and that branches are restocked from.
_Avoid_: Central stock, main branch

### Buying

**Order**:
A purchase made in the mobile app and delivered to the customer from the central warehouse.
_Avoid_: Sale, purchase

**Awaiting payment**:
A card order that Stripe hasn't confirmed as paid. It holds its books, and is cancelled if it isn't paid within an hour.
_Avoid_: Unpaid, pending

**Sale**:
A purchase made in person at a branch and recorded by an employee.
_Avoid_: Order, purchase

**Delivery fee**:
A fixed charge added to small orders. Larger orders are delivered free.
_Avoid_: Shipping cost, postage

**Restock request**:
An employee's request to move copies of a book from the central warehouse to their branch, decided by an admin.
_Avoid_: Order, supply request

### Lending

**Library copy**:
A copy at a branch that can be lent but not sold.
_Avoid_: Borrow quantity

**Reservation**:
A time-limited hold on a library copy at one branch, waiting for the customer to pick it up.
_Avoid_: Booking, pre-order

**Loan**:
A library copy the customer has taken home and has to return by a due date. If its branch is removed, the customer may keep it: it no longer counts toward their limit, and they can reserve or borrow the same title again.
_Avoid_: Borrowing, rental

**Overdue**:
A loan that is past its due date and has not been returned. A loan from a removed branch is never overdue.
_Avoid_: Late

**Availability alert**:
A customer's request to be emailed when a book has a free library copy at a chosen branch. It does not hold the copy.
_Avoid_: Notification request, waiting list, queue

**Rating**:
A customer's score from 1 to 5 for a book they have borrowed or received.
_Avoid_: Review

**Penalty point**:
A mark against a customer for returning an overdue loan or letting a reservation expire. It stops counting after a fixed period.
_Avoid_: Fine, strike

**Blocked**:
Having enough active penalty points that the customer cannot reserve or borrow. A blocked customer can still log in and buy.
_Avoid_: Banned, disabled

### People

**Account**:
The login that a customer, employee or admin signs in with: a name, an email address and a password.
_Avoid_: User

**Demo account**:
A sample account whose password is published so visitors can look around. Its email and password can't be changed.
_Avoid_: Test account, guest

**Customer**:
A person who buys, reserves or borrows books through the mobile app.
_Avoid_: User, client, member

**Employee**:
A person who works at one branch and records its sales, reservations and loans.
_Avoid_: Worker, staff member

**Admin**:
A person who manages the catalogue, branches, employees and orders across all branches.
_Avoid_: Manager

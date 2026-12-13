# Getting started

> Placeholder: a ten-minute first program arrives with tables in milestone 2.

Open the REPL with `sinew` and type an expression:

```sinew
> 0.1 + 0.2 == 0.3
true
> price: dec(2) = 10.005
> price
10.01
> fn net(x) = x * 0.77
> 100 | net
77.00
```

Numbers are exact decimals, so sums of money come out exact to the cent. `dec(places, round: mode)` fixes the number of places and the rounding rule: `nearest` (the default), `even`, `up`, `down` or `zero`.

Create a project and run it:

```sh
sinew new project hello
cd hello
sinew run
```
